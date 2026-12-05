using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Plugin.Services;
using DalamudMCP.Plugin.Hosting;
using DalamudMCP.Protocol;
using MemoryPack;
using Microsoft.Extensions.DependencyInjection;

namespace DalamudMCP.Plugin.Services;

public sealed class OperationJobService(IServiceProvider services, OperationActivity activity, GameEventBufferService events,
    NavigationService navigation, IFramework framework) : IAsyncDisposable
{
    private volatile bool disposed;
    private readonly object sync = new();
    private readonly Dictionary<string, Job> jobs = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Allowed =
    [
        "world.snapshot", "player.context", "target.context", "condition.context", "addon.list", "addon.tree", "addon.strings",
        "addon.controls", "addon.control", "addon.select.menu-item", "navigation.start", "navigation.wait", "navigation.status", "navigation.stop",
        "target.object", "interact.with.target", "game.action.resolve", "game.action.execute", "combat.snapshot", "combat.gauge", "events.wait", "events.query"
    ];

    public OperationJobSnapshot Start(string stepsJson, int timeoutSeconds)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (stepsJson.Length > 65536 || timeoutSeconds is < 1 or > 600) throw new ArgumentException("Job input or deadline exceeds limits.");
        using JsonDocument document = JsonDocument.Parse(stepsJson);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() is < 1 or > 32)
            throw new ArgumentException("steps-json must contain 1 to 32 steps.");
        List<Step> steps = [];
        foreach (var element in document.RootElement.EnumerateArray())
        {
            string? operation = element.GetProperty("operation").GetString();
            if (operation is null || !Allowed.Contains(operation)) throw new ArgumentException($"Operation is not supported in jobs: {operation}");
            JsonElement arguments = element.TryGetProperty("arguments", out var args) ? args.Clone() : JsonSerializer.SerializeToElement(new { });
            if (arguments.ValueKind != JsonValueKind.Object) throw new ArgumentException("Step arguments must be an object.");
            steps.Add(new(operation, arguments));
        }
        string id = Guid.NewGuid().ToString("N");
        activity.Reserve(id);
        Job job = new(id, steps.ToArray(), timeoutSeconds);
        lock (sync)
        {
            foreach (string key in jobs.Where(pair => pair.Value.Task.IsCompleted && pair.Value.Snapshot.State != "stop_unconfirmed").Select(pair => pair.Key).Take(Math.Max(0, jobs.Count - 31)).ToArray())
            {
                jobs[key].Cancellation.Dispose();
                jobs.Remove(key);
            }
            jobs.Add(id, job);
            job.Task = Task.Run(() => Run(job));
        }
        return job.Snapshot;
    }

    public OperationJobSnapshot Status(string id) { lock (sync) return Get(id).Snapshot; }
    public OperationJobSnapshot Cancel(string id)
    {
        lock (sync)
        {
            Job job = Get(id);
            job.UserCancelled = true;
            job.Cancellation.Cancel();
            if (job.Task.IsCompleted && job.Snapshot.State == "stop_unconfirmed") job.Task = Task.Run(() => Cleanup(job, "cancelled"));
            return job.Snapshot;
        }
    }
    public async ValueTask<OperationJobSnapshot> Wait(string id, int timeoutMs, CancellationToken ct)
    {
        if (timeoutMs is < 0 or > 30000) throw new ArgumentException("timeout-ms must be 0 to 30000.");
        Task task;
        lock (sync) task = Get(id).Task;
        try { await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
        return Status(id);
    }

    private Job Get(string id) => jobs.TryGetValue(id, out Job? job) ? job : throw new ArgumentException("job_not_found");
    private void Update(Job job, string state, int completed, string? error)
    {
        lock (sync) job.Snapshot = new(job.Id, state, completed, job.Steps.Length, error, job.NavigationId, job.Results.ToArray());
        events.Publish("job.changed", new { job.Id, state, completed, error }, job.Id);
    }
    private async Task Run(Job job)
    {
        job.Cancellation.CancelAfter(TimeSpan.FromSeconds(job.TimeoutSeconds));
        try
        {
            // Start only after the outer jobs.start mutation has returned.
            while (activity.IsExecuting) await Task.Delay(10, job.Cancellation.Token).ConfigureAwait(false);
            Update(job, "running", 0, null);
            for (int index = 0; index < job.Steps.Length; index++)
            {
                job.Cancellation.Token.ThrowIfCancellationRequested();
                Step step = job.Steps[index];
                JsonObject args = JsonNode.Parse(step.Arguments.GetRawText())!.AsObject();
                if (args["operationId"]?.ToString() == "$navigation")
                    args["operationId"] = job.NavigationId ?? throw new ArgumentException("No navigation was started by this job.");
                // A job may only wait for or cancel its own navigation.
                if (step.Operation is "navigation.wait" or "navigation.stop")
                    if (job.NavigationId is null || args["operationId"]?.ToString() != job.NavigationId)
                        throw new ArgumentException("Jobs may only manage their own navigation.");
                if (step.Operation == "navigation.start") job.NavigationMayBeOwned = true;
                ProtocolResponseEnvelope response = await Dispatch(job, step.Operation, args, job.Cancellation.Token).ConfigureAwait(false);
                if (!response.Success) throw new InvalidOperationException($"{step.Operation}: {response.ErrorCode}: {response.ErrorMessage}");
                string payload = response.Payload is null ? "null" : System.Text.Encoding.UTF8.GetString(response.Payload);
                using JsonDocument result = JsonDocument.Parse(payload);
                JsonElement root = result.RootElement;
                if (step.Operation == "navigation.start" && root.TryGetProperty("operationId", out var navId)) job.NavigationId = navId.GetString();
                if (root.ValueKind == JsonValueKind.Object)
                {
                    foreach (string field in new[] { "success", "succeeded" })
                        if (root.TryGetProperty(field, out var success) && success.ValueKind == JsonValueKind.False)
                            throw new InvalidOperationException($"{step.Operation}: domain_failure: {payload[..Math.Min(1000, payload.Length)]}");
                    if (root.TryGetProperty("timedOut", out var timedOut) && timedOut.ValueKind == JsonValueKind.True)
                        throw new InvalidOperationException($"{step.Operation}: wait_timed_out");
                    JsonElement navState = root.TryGetProperty("navigation", out var nav) ? nav : root;
                    if (navState.ValueKind == JsonValueKind.Object && navState.TryGetProperty("state", out var state) && state.GetString() is "failed" or "timed_out" or "stop_unconfirmed")
                        throw new InvalidOperationException($"{step.Operation}: {state.GetString()}");
                }
                job.Results.Add(new(index, step.Operation, payload.Length <= 16000 ? payload : null, payload.Length > 16000));
                Update(job, "running", index + 1, null);
            }
            await Cleanup(job, "completed").ConfigureAwait(false);
        }
        catch (OperationCanceledException) { await Cleanup(job, job.UserCancelled ? "cancelled" : "timed_out").ConfigureAwait(false); }
        catch (Exception exception)
        {
            Update(job, "failed", job.Results.Count, exception.Message);
            await Cleanup(job, "failed").ConfigureAwait(false);
        }
    }

    private async ValueTask<ProtocolResponseEnvelope> Dispatch(Job job, string operation, JsonObject args, CancellationToken ct) =>
        await activity.AsOwner(job.Id, () => services.GetRequiredService<OperationProtocolDispatcher>().DispatchAsync(
            new ProtocolRequestEnvelope(ProtocolContract.CurrentVersion, operation, Guid.NewGuid().ToString("N"),
                ProtocolPayloadFormat.Json, ProtocolPayloadFormat.Json, System.Text.Encoding.UTF8.GetBytes(args.ToJsonString())), ct)).ConfigureAwait(false);

    private async Task Cleanup(Job job, string finalState)
    {
        if (disposed) return;
        try
        {
            if (job.NavigationId is null && job.NavigationMayBeOwned)
                job.NavigationId = (await navigation.StatusAsync(null, CancellationToken.None).ConfigureAwait(false)).OperationId;
            if (job.NavigationId is string id)
            {
                NavigationSnapshot state = await navigation.StatusAsync(id, CancellationToken.None).ConfigureAwait(false);
                if (state.Active)
                {
                    Update(job, "stopping", job.Results.Count, job.Snapshot.Error);
                    state = await navigation.StopAsync(id, CancellationToken.None).ConfigureAwait(false);
                    long started = Stopwatch.GetTimestamp();
                    while (state.Active && Stopwatch.GetElapsedTime(started).TotalSeconds < 6)
                    {
                        await Task.Delay(100).ConfigureAwait(false);
                        state = await navigation.StatusAsync(id, CancellationToken.None).ConfigureAwait(false);
                    }
                    if (finalState == "completed") finalState = "incomplete_navigation";
                }
                if (!state.StoppedConfirmed) { Update(job, "stop_unconfirmed", job.Results.Count, "Navigation stop is unconfirmed; mutation ownership retained."); return; }
            }
            Update(job, finalState, job.Results.Count, job.Snapshot.Error);
            activity.Release(job.Id);
        }
        catch (Exception exception) { Update(job, "stop_unconfirmed", job.Results.Count, exception.Message); }
    }

    public ValueTask DisposeAsync()
    {
        if (disposed) return ValueTask.CompletedTask;
        disposed = true;
        Job[] pending;
        lock (sync) { pending = jobs.Values.ToArray(); foreach (Job job in pending) job.Cancellation.Cancel(); }
        // Plugin disposal can run on the Framework thread. Never block it on a worker
        // awaiting that same thread. NavigationService.Dispose performs the stop there.
        Task completion = Task.WhenAll(pending.Select(job => job.Task));
        async Task Finish()
        {
            await completion.ConfigureAwait(false);
            foreach (Job job in pending) job.Cancellation.Dispose();
        }
        Task finishing = Finish();
        return framework.IsInFrameworkUpdateThread ? ValueTask.CompletedTask : new ValueTask(finishing);
    }

    private sealed record Step(string Operation, JsonElement Arguments);
    private sealed class Job(string id, Step[] steps, int timeoutSeconds)
    {
        public string Id { get; } = id;
        public Step[] Steps { get; } = steps;
        public int TimeoutSeconds { get; } = timeoutSeconds;
        public CancellationTokenSource Cancellation { get; } = new();
        public Task Task { get; set; } = Task.CompletedTask;
        public string? NavigationId { get; set; }
        public bool NavigationMayBeOwned { get; set; }
        public bool UserCancelled { get; set; }
        public List<OperationJobStepResult> Results { get; } = [];
        public OperationJobSnapshot Snapshot { get; set; } = new(id, "queued", 0, steps.Length, null, null, []);
    }
}
[MemoryPackable]
public sealed partial record OperationJobStepResult(int Index, string Operation, string? ResultJson, bool ResultOmitted);
[MemoryPackable]
public sealed partial record OperationJobSnapshot(string JobId, string State, int CompletedSteps, int TotalSteps, string? Error,
    string? NavigationId, OperationJobStepResult[] Results);
