namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class SessionStateOperationTests
{
    [Theory]
    [InlineData(false, false, "_TitleMenu", "title")]
    [InlineData(false, false, "MovieStaffList", "title-movie")]
    [InlineData(false, false, "_CharaSelectListMenu", "character-select")]
    [InlineData(false, false, "TitleConnect", "connecting")]
    [InlineData(false, false, "TitleDCWorldMap", "data-center-select")]
    [InlineData(false, false, "LobbyWKT", "login-wait")]
    [InlineData(false, false, "CursorAddon", "unknown")]
    [InlineData(true, false, "CursorAddon", "world-not-ready")]
    [InlineData(true, true, "CursorAddon", "in-world")]
    [InlineData(true, true, "NowLoading", "loading")]
    public void UsesPositiveUiEvidence(bool loggedIn, bool playerReady, string addon, string expected)
        => Assert.Equal(expected, SessionStateOperation.Classify(loggedIn, playerReady, [addon]));

    [Fact]
    public void LoadingAndQueueTakePrecedenceOverUnderlyingScreen()
    {
        Assert.Equal("loading", SessionStateOperation.Classify(false, false, ["_TitleMenu", "NowLoading"]));
        Assert.Equal("login-wait", SessionStateOperation.Classify(false, false, ["CharaSelect", "LobbyWKT"]));
        Assert.Equal("unknown", SessionStateOperation.Classify(false, false, []));
    }
}
