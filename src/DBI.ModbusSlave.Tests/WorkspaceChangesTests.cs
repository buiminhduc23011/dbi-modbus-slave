using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Tests;

public class WorkspaceChangesTests
{
    [Theory]
    [InlineData(WorkspaceChoice.Cancel, false, false)]
    [InlineData(WorkspaceChoice.Discard, false, true)]
    [InlineData(WorkspaceChoice.Save, false, false)]
    [InlineData(WorkspaceChoice.Save, true, true)]
    public void ReplacementHonorsDecisionAndSaveOutcome(WorkspaceChoice choice, bool saved, bool expected)
    {
        var changes = new WorkspaceChanges();
        changes.MarkChanged();
        bool Save()
        {
            Assert.Equal(WorkspaceChoice.Save, choice);
            if (saved) changes.MarkSaved(changes.Revision);
            return saved;
        }
        Assert.Equal(expected, changes.CanReplace(false, () => choice, Save));
    }

    [Fact]
    public void CleanAndSmokeSkipPromptAndChangesDuringSaveRemainDirty()
    {
        var changes = new WorkspaceChanges();
        Assert.True(changes.CanReplace(false, () => throw new Exception(), () => throw new Exception()));
        changes.MarkChanged();
        Assert.True(changes.CanReplace(true, () => throw new Exception(), () => throw new Exception()));
        Assert.False(changes.CanReplace(false, () => WorkspaceChoice.Save, () =>
        {
            long captured = changes.Revision;
            changes.MarkChanged();
            changes.MarkSaved(captured);
            return true;
        }));
    }
}
