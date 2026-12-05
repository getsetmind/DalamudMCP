using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class AddonSiblingTraversalTests
{
    [Fact]
    public unsafe void TraversesAllSiblingsWhenChildPointsToLastSibling()
    {
        AtkResNode first = default;
        AtkResNode middle = default;
        AtkResNode last = default;
        first.NextSiblingNode = &middle;
        middle.PrevSiblingNode = &first;
        middle.NextSiblingNode = &last;
        last.PrevSiblingNode = &middle;

        Assert.Equal([(nint)(&last), (nint)(&middle), (nint)(&first)], AddonTreeOperation.GetSiblingNodes(&last));
    }

    [Fact]
    public unsafe void NullChildReturnsNoSiblings()
    {
        Assert.Empty(AddonTreeOperation.GetSiblingNodes(null));
    }

    [Fact]
    public unsafe void CyclicChainFailsInsteadOfHangingTheFrameworkThread()
    {
        AtkResNode node = default;
        node.PrevSiblingNode = &node;
        bool rejected = false;
        try
        {
            AddonTreeOperation.GetSiblingNodes(&node);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Assert.True(rejected);
    }
}
