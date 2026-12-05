using DalamudMCP.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("jobs.start", Description = "Starts 1-32 explicit operation steps. Each step passes normal authorization. Provide a JSON array of {operation,arguments}; arguments use request property names (camelCase). navigation.wait/stop may use operationId=$navigation. Jobs retain mutation ownership; reads/cancel remain available. State is session-local and is not resumed after reload.", Summary = "Starts an operation job.")]
[CliCommand("jobs", "start")]
[McpTool("start_operation_job")]
public sealed partial class JobStartOperation(OperationJobService jobs) : IOperation<JobStartOperation.Request, OperationJobSnapshot>
{
    public ValueTask<OperationJobSnapshot> ExecuteAsync(Request request, OperationContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(jobs.Start(request.StepsJson, request.TimeoutSeconds ?? 60));
    }
    [MemoryPackable, ProtocolOperation("jobs.start")]
    public sealed partial class Request
    {
        [Option("steps-json", Description = "JSON array of operation/arguments steps.")] public string StepsJson { get; init; } = string.Empty;
        [Option("timeout-seconds", Description = "Job deadline, 1 to 600 seconds.", Required = false)] public int? TimeoutSeconds { get; init; }
    }
}

[Operation("jobs.status", Description = "Gets a session-local job and its step results.", Summary = "Gets a job.")]
[CliCommand("jobs", "status")]
[McpTool("get_operation_job")]
public sealed partial class JobStatusOperation(OperationJobService jobs) : IOperation<JobStatusOperation.Request, OperationJobSnapshot>
{
    public ValueTask<OperationJobSnapshot> ExecuteAsync(Request request, OperationContext context) => ValueTask.FromResult(jobs.Status(request.JobId));
    [MemoryPackable, ProtocolOperation("jobs.status")]
    public sealed partial class Request
    {
        [Option("job-id", Description = "Job ID.")] public string JobId { get; init; } = string.Empty;
    }
}

[Operation("jobs.wait", Description = "Waits up to 30 seconds for a job. An active returned state means it is still running; wait timeout does not cancel the job.", Summary = "Waits for a job.")]
[CliCommand("jobs", "wait")]
[McpTool("wait_operation_job")]
public sealed partial class JobWaitOperation(OperationJobService jobs) : IOperation<JobWaitOperation.Request, OperationJobSnapshot>
{
    public ValueTask<OperationJobSnapshot> ExecuteAsync(Request request, OperationContext context) => jobs.Wait(request.JobId, request.TimeoutMilliseconds ?? 10000, context.CancellationToken);
    [MemoryPackable, ProtocolOperation("jobs.wait")]
    public sealed partial class Request
    {
        [Option("job-id", Description = "Job ID.")] public string JobId { get; init; } = string.Empty;
        [Option("timeout-ms", Description = "Maximum wait, 0 to 30000 ms.", Required = false)] public int? TimeoutMilliseconds { get; init; }
    }
}

[Operation("jobs.cancel", Description = "Requests cancellation and cleanup of owned navigation. Poll status/wait to confirm termination; retries unconfirmed cleanup.", Summary = "Cancels a job.")]
[CliCommand("jobs", "cancel")]
[McpTool("cancel_operation_job")]
public sealed partial class JobCancelOperation(OperationJobService jobs) : IOperation<JobCancelOperation.Request, OperationJobSnapshot>
{
    public ValueTask<OperationJobSnapshot> ExecuteAsync(Request request, OperationContext context) => ValueTask.FromResult(jobs.Cancel(request.JobId));
    [MemoryPackable, ProtocolOperation("jobs.cancel")]
    public sealed partial class Request
    {
        [Option("job-id", Description = "Job ID.")] public string JobId { get; init; } = string.Empty;
    }
}
