namespace DalamudMCP.Plugin.Operations.Tests;

public sealed class DalamudLogOperationTests
{
    [Fact]
    public void CursorReadsOnlyNewCompleteLinesAndResetsAfterTruncation()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "[Demo] loaded\n[Demo] token=private\n");
            var first = DalamudLogOperation.Read(path, new() { PluginName = "Demo" });
            Assert.Equal(["[Demo] loaded"], first.Lines);
            Assert.Empty(DalamudLogOperation.Read(path, new() { Cursor = first.NextCursor }).Lines);
            File.AppendAllText(path, "[Demo] partial");
            var partial = DalamudLogOperation.Read(path, new() { Cursor = first.NextCursor });
            Assert.Empty(partial.Lines);
            File.AppendAllText(path, " complete\n");
            var next = DalamudLogOperation.Read(path, new() { Cursor = partial.NextCursor });
            Assert.Equal(["[Demo] partial complete"], next.Lines);
            File.WriteAllText(path, "reset\n");
            Assert.True(DalamudLogOperation.Read(path, new() { Cursor = next.NextCursor }).CursorReset);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LimitReportsOmittedLines()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "one\ntwo\nthree\n");
            var result = DalamudLogOperation.Read(path, new() { Limit = 1 });
            Assert.Equal(["three"], result.Lines);
            Assert.True(result.Truncated);
        }
        finally { File.Delete(path); }
    }
}
