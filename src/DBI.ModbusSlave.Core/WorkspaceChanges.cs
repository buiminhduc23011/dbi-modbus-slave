namespace DBI.ModbusSlave.Core;

public enum WorkspaceChoice { Save, Discard, Cancel }

public sealed class WorkspaceChanges
{
    private long revision;
    private long baseline;
    public long Revision => Interlocked.Read(ref revision);
    public void MarkChanged() => Interlocked.Increment(ref revision);
    public void MarkSaved(long capturedRevision) => Interlocked.Exchange(ref baseline, capturedRevision);
    public bool CanReplace(bool unattended, Func<WorkspaceChoice> choose, Func<bool> save)
    {
        if (unattended || Revision == Interlocked.Read(ref baseline)) return true;
        return choose() switch
        {
            WorkspaceChoice.Save => save() && Revision == Interlocked.Read(ref baseline),
            WorkspaceChoice.Discard => true,
            _ => false
        };
    }
}
