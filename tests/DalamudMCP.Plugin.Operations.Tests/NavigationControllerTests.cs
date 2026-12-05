using System.Numerics;
using DalamudMCP.Plugin.Services;

namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class NavigationControllerTests
{
    [Fact]
    public void AcceptanceIsNotArrivalAndArrivalRequiresStopped()
    {
        Driver driver = new();
        NavigationController controller = new(driver, () => 0);
        Assert.Equal("pathfinding", controller.Start(new(2, 0, 0), false, 0.5f, 60).State);
        Assert.Throws<InvalidOperationException>(() => controller.Start(new(3, 0, 0), false, 0.5f, 60));
        driver.Observation = driver.Observation with { Position = new(2, 0, 0), Pathfinding = false, Moving = true };
        controller.Tick();
        Assert.True(controller.Current.Active);
        driver.Observation = driver.Observation with { Moving = false };
        controller.Tick();
        Assert.Equal("arrived", controller.Current.State);
        Assert.True(controller.Current.StoppedConfirmed);
    }

    [Fact]
    public void FailedStopRetainsOwnershipAndCanBeRetried()
    {
        double now = 0;
        Driver driver = new() { StopWorks = false };
        NavigationController controller = new(driver, () => now);
        string id = controller.Start(new(20, 0, 0), false, 0.5f, 1).OperationId!;
        now = 2;
        controller.Tick();
        Assert.Equal("stopping", controller.Current.State);
        now = 8;
        controller.Tick();
        Assert.Equal("stop_unconfirmed", controller.Current.State);
        Assert.True(controller.Current.Active);
        driver.StopWorks = true;
        Assert.Equal("cancelled", controller.Stop(id).State);
        Assert.False(controller.Current.Active);
    }

    [Fact]
    public void TerritoryChangeStopsAndDoesNotBecomeArrival()
    {
        Driver driver = new();
        NavigationController controller = new(driver, () => 0);
        controller.Start(new(2, 0, 0), false, 0.5f, 60);
        driver.Observation = driver.Observation with { Territory = 2 };
        controller.Tick();
        controller.Tick();
        Assert.Equal("territory_changed", controller.Current.Reason);
        Assert.Equal("failed", controller.Current.State);
        Assert.Equal(1, driver.StopCalls);
    }

    [Fact]
    public void StaleStopCannotCancelNewMove()
    {
        Driver driver = new();
        NavigationController controller = new(driver, () => 0);
        string old = controller.Start(new(2, 0, 0), false, 0.5f, 60).OperationId!;
        controller.Stop(old);
        controller.Start(new(3, 0, 0), false, 0.5f, 60);
        Assert.Throws<ArgumentException>(() => controller.Stop(old));
        Assert.True(controller.Current.Active);
    }

    private sealed class Driver : INavigationDriver
    {
        public NavigationObservation Observation { get; set; } = new(true, true, 1, Vector3.Zero, false, false);
        public bool StopWorks { get; set; } = true;
        public int StopCalls { get; private set; }
        public NavigationObservation Observe() => Observation;
        public bool Start(Vector3 destination, bool fly)
        {
            Observation = Observation with { Pathfinding = true };
            return true;
        }
        public void Stop()
        {
            StopCalls++;
            if (StopWorks) Observation = Observation with { Pathfinding = false, Moving = false };
        }
    }
}
