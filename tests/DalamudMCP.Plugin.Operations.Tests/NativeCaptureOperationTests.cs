namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class NativeCaptureOperationTests
{
    [Fact]
    public void CropUsesOriginalPixelCoordinates()
    {
        Assert.Equal((10, 20, 40, 50), NativeCaptureOperation.ValidateRegion(100, 100, 10, 20, 40, 50));
        Assert.Equal((0, 0, 100, 200), NativeCaptureOperation.ValidateRegion(100, 200, null, null, null, null));
    }
    [Theory]
    [InlineData(-1, 20)]
    [InlineData(90, 20)]
    [InlineData(0, 0)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void CropRejectsInvalidOrOverflowingBounds(int x, int width)
    {
        Assert.Throws<ArgumentException>(() => NativeCaptureOperation.ValidateRegion(100, 100, x, 0, width, 30));
    }
}
