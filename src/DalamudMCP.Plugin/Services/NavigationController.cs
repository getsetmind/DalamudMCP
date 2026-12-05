using System.Numerics;
using MemoryPack;

namespace DalamudMCP.Plugin.Services;

internal interface INavigationDriver
{
    public NavigationObservation Observe();
    public bool Start(Vector3 destination, bool fly);
    public void Stop();
}

internal sealed record NavigationObservation(bool Available, bool LoggedIn, uint Territory, Vector3 Position, bool Pathfinding, bool Moving, bool MeshReady = true);

internal sealed class NavigationController(INavigationDriver driver, Func<double> now)
{
    private double deadline;
    private double stopDeadline;
    private string? stoppingReason;
    private Vector3 destination;
    private float tolerance;
    private uint territory;
    private NavigationSnapshot snapshot = new(null, "idle", false, null, 0, 0, 0, null, false);

    public NavigationSnapshot Current => snapshot;

    public NavigationSnapshot Start(Vector3 point, bool fly, float arrivalTolerance, double timeoutSeconds)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z) ||
            !float.IsFinite(arrivalTolerance) || arrivalTolerance is < 0.1f or > 5 ||
            !double.IsFinite(timeoutSeconds) || timeoutSeconds is < 1 or > 600)
            throw new ArgumentException("Invalid destination, tolerance (0.1-5), or timeout (1-600 seconds).");
        if (snapshot.Active)
            throw new InvalidOperationException("navigation_busy: stop the current operation first.");
        NavigationObservation observation = driver.Observe();
        if (!observation.Available || !observation.LoggedIn)
            throw new InvalidOperationException(!observation.Available ? "vnavmesh_unavailable" : "not_logged_in");
        if (!observation.MeshReady) throw new InvalidOperationException("vnavmesh_not_ready");
        if (observation.Moving || observation.Pathfinding)
            throw new InvalidOperationException("external_navigation_busy");
        destination = point;
        tolerance = arrivalTolerance;
        territory = observation.Territory;
        deadline = now() + timeoutSeconds;
        stoppingReason = null;
        snapshot = new(Guid.NewGuid().ToString("N"), "starting", true, null, point.X, point.Y, point.Z,
            Vector3.Distance(point, observation.Position), false);
        try
        {
            if (!driver.Start(point, fly))
            {
                RequestStop("pathfind_start_rejected");
                Tick();
                return snapshot;
            }
            snapshot = snapshot with { State = "pathfinding" };
        }
        catch (Exception)
        {
            RequestStop("start_error");
        }
        return snapshot;
    }

    public NavigationSnapshot Stop(string operationId)
    {
        RequireId(operationId);
        if (snapshot.Active)
            RequestStop("cancelled");
        Tick();
        return snapshot;
    }

    public NavigationSnapshot Status(string? operationId)
    {
        if (operationId is not null) RequireId(operationId);
        Tick();
        return snapshot;
    }

    private void RequireId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id != snapshot.OperationId)
            throw new ArgumentException("Unknown navigation operation ID; only the most recent operation is retained.");
    }

    public void Tick()
    {
        if (!snapshot.Active) return;
        try
        {
            NavigationObservation observation = driver.Observe();
            if (!observation.Available)
            {
                if (stoppingReason is null) RequestStop("vnavmesh_unavailable");
                CheckStopDeadline();
                return;
            }
            if (stoppingReason is not null)
            {
                if (!observation.Pathfinding && !observation.Moving)
                {
                    Finish(stoppingReason == "cancelled" ? "cancelled" : stoppingReason == "timeout" ? "timed_out" : "failed", stoppingReason, true);
                    return;
                }
                CheckStopDeadline();
                return;
            }
            if (!observation.LoggedIn || observation.Territory != territory)
            {
                RequestStop(!observation.LoggedIn ? "logged_out" : "territory_changed");
                return;
            }
            float distance = Vector3.Distance(destination, observation.Position);
            snapshot = snapshot with { Distance = distance, State = observation.Pathfinding ? "pathfinding" : "moving" };
            if (!observation.Pathfinding && !observation.Moving)
            {
                Finish(distance <= tolerance ? "arrived" : "failed", distance <= tolerance ? null : "stopped_before_destination", true);
                return;
            }
            if (now() >= deadline) RequestStop("timeout");
        }
        catch (Exception)
        {
            if (stoppingReason is null) RequestStop("observation_error");
            CheckStopDeadline();
        }
    }

    private void RequestStop(string reason)
    {
        stoppingReason = reason;
        stopDeadline = now() + 5;
        snapshot = snapshot with { State = "stopping", Reason = reason };
        try { driver.Stop(); }
        catch (Exception) { snapshot = snapshot with { Reason = reason + ":stop_dispatch_failed" }; }
    }

    private void CheckStopDeadline()
    {
        // Keep ownership if stop was not confirmed; a later explicit stop may retry.
        if (now() >= stopDeadline)
            snapshot = snapshot with { State = "stop_unconfirmed", Active = true, StoppedConfirmed = false };
    }

    private NavigationSnapshot Finish(string state, string? reason, bool stopped)
    {
        snapshot = snapshot with { State = state, Reason = reason, Active = false, StoppedConfirmed = stopped };
        return snapshot;
    }
}

[MemoryPackable]
public sealed partial record NavigationSnapshot(string? OperationId, string State, bool Active, string? Reason,
    float X, float Y, float Z, float? Distance, bool StoppedConfirmed);
