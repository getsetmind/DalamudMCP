using System.Diagnostics;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace DalamudMCP.Plugin.Services;

public sealed class NavigationService : IDisposable
{
    private readonly IFramework framework;
    private readonly NavigationController controller;
    private volatile bool active;
    private bool disposed;

    public NavigationService(IFramework framework, IClientState client, IObjectTable objects, IDalamudPluginInterface pi)
    {
        this.framework = framework;
        controller = new(new Driver(client, objects, pi), () => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);
        framework.Update += OnUpdate;
    }

    public bool Active => active;

    public NavigationSnapshot StartOnFramework(Vector3 destination, bool fly, float tolerance = 0.5f, double timeoutSeconds = 60)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!framework.IsInFrameworkUpdateThread) throw new InvalidOperationException("Framework thread required.");
        try { return controller.Start(destination, fly, tolerance, timeoutSeconds); }
        finally { active = controller.Current.Active; }
    }

    public async ValueTask<NavigationSnapshot> StartAsync(Vector3 destination, bool fly, float tolerance, double timeoutSeconds, CancellationToken ct) =>
        await framework.RunOnFrameworkThread(() =>
        {
            ct.ThrowIfCancellationRequested();
            return StartOnFramework(destination, fly, tolerance, timeoutSeconds);
        }).ConfigureAwait(false);

    public async ValueTask<NavigationSnapshot> StatusAsync(string? id, CancellationToken ct) =>
        await framework.RunOnFrameworkThread(() =>
        {
            ct.ThrowIfCancellationRequested();
            NavigationSnapshot result = controller.Status(id);
            active = result.Active;
            return result;
        }).ConfigureAwait(false);

    public async ValueTask<NavigationSnapshot> StopAsync(string id, CancellationToken ct) =>
        await framework.RunOnFrameworkThread(() =>
        {
            ct.ThrowIfCancellationRequested();
            NavigationSnapshot result = controller.Stop(id);
            active = result.Active;
            return result;
        }).ConfigureAwait(false);

    private void OnUpdate(IFramework _)
    {
        controller.Tick();
        active = controller.Current.Active;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        framework.Update -= OnUpdate;
        if (controller.Current.Active && controller.Current.OperationId is string id)
        {
            if (framework.IsInFrameworkUpdateThread) controller.Stop(id);
            else framework.RunOnFrameworkThread(() => controller.Stop(id)).GetAwaiter().GetResult();
        }
    }

    private sealed class Driver(IClientState client, IObjectTable objects, IDalamudPluginInterface pi) : INavigationDriver
    {
        public NavigationObservation Observe()
        {
            var ready = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
            var path = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
            var finding = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
            bool available = ready.HasFunction && path.HasFunction && finding.HasFunction;
            return new(available, client.IsLoggedIn && objects.LocalPlayer is not null, client.TerritoryType,
                objects.LocalPlayer?.Position ?? default, available && finding.InvokeFunc(), available && path.InvokeFunc(), available && ready.InvokeFunc());
        }
        public bool Start(Vector3 destination, bool fly) =>
            pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo").InvokeFunc(destination, fly);
        public void Stop()
        {
            // Cancel pending pathfinding as well as an already running path.
            try { pi.GetIpcSubscriber<object>("vnavmesh.Nav.PathfindCancelAll").InvokeAction(); }
            finally { pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction(); }
        }
    }
}
