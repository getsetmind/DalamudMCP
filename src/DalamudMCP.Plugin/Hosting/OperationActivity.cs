namespace DalamudMCP.Plugin.Hosting;

public sealed class OperationActivity
{
    private readonly object sync = new();
    private bool executing;
    private string? owner;
    private readonly AsyncLocal<string?> caller = new();

    public bool IsExecuting { get { lock (sync) return executing; } }
    public string? Owner { get { lock (sync) return owner; } }
    public bool TryEnter()
    {
        lock (sync)
        {
            if (executing || (owner is not null && caller.Value != owner)) return false;
            executing = true;
            return true;
        }
    }
    public void Exit() { lock (sync) executing = false; }
    public void Reserve(string id)
    {
        lock (sync)
        {
            if (owner is not null) throw new InvalidOperationException("job_busy");
            owner = id;
        }
    }
    public void Release(string id) { lock (sync) if (owner == id) owner = null; }
    internal async ValueTask<T> AsOwner<T>(string id, Func<ValueTask<T>> action)
    {
        if (Owner != id) throw new InvalidOperationException("job_ownership_lost");
        string? prior = caller.Value;
        caller.Value = id;
        try { return await action().ConfigureAwait(false); }
        finally { caller.Value = prior; }
    }
}
