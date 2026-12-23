using DalamudMCP.Plugin.Services;

namespace DalamudMCP.Plugin.Tests;

public sealed class AddonRowClickTests
{
    [Theory]
    [InlineData(1, 1, true, "Example", "Example", false, true)]
    [InlineData(0, 1, true, "Example", "Example", false, false)]
    [InlineData(1, 1, false, "Example", "Example", false, false)]
    [InlineData(1, 1, true, "Example", "Example", true, false)]
    [InlineData(1, 1, true, "Example", "example", false, false)]
    [InlineData(1, 1, true, "", "", false, false)]
    [InlineData(1, 1, true, null, null, false, false)]
    [InlineData(-1, -1, true, "Example", "Example", false, false)]
    [InlineData(100, 100, true, "Example", "Example", false, false)]
    public void Row_click_requires_the_same_visible_selection(int index, int selected, bool visible,
        string? expectedLabel, string? label, bool disabled, bool allowed)
    {
        Assert.Equal(allowed, AddonControlService.CanClickRow(index, selected, visible, expectedLabel, label, disabled));
    }
}
