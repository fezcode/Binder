using System.Runtime.InteropServices;
using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

public class OperationProblemsTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void StallWatch_WarnsOnceAfterTheLimitOfSilence()
    {
        var watch = new StallWatch(TimeSpan.FromSeconds(10), T0);
        Assert.False(watch.ShouldWarn(T0.AddSeconds(9)));
        watch.Beat(T0.AddSeconds(9));
        Assert.False(watch.ShouldWarn(T0.AddSeconds(18)));
        Assert.True(watch.ShouldWarn(T0.AddSeconds(19)));
        Assert.False(watch.ShouldWarn(T0.AddSeconds(60))); // once per operation
        Assert.Equal(TimeSpan.FromSeconds(51), watch.Quiet(T0.AddSeconds(60)));
    }

    [Fact]
    public void Report_OneFailureNamesTheItemAndTheReason()
    {
        var report = ProblemReport.Build([new OpFailure(@"C:\a\notes.txt", "Access is denied.")], "deleted", _ => []);
        Assert.Equal("“notes.txt” couldn't be deleted", report.Title);
        Assert.Equal("Access is denied.", report.Message);
        Assert.Empty(report.Lines);
    }

    [Fact]
    public void Report_AFileInUseNamesTheProgramHoldingIt()
    {
        var failure = new OpFailure(@"C:\a\plan.docx", "It's in use by another program.", InUse: true);
        Assert.Equal("It's open in Word. Close it there and try again.", ProblemReport.Build([failure], "moved", _ => ["Word"]).Message);
        Assert.Equal("It's open in Word and Excel. Close it there and try again.", ProblemReport.Build([failure], "moved", _ => ["Word", "Excel"]).Message);
        Assert.Equal("It's open in A, B and 2 more. Close it there and try again.", ProblemReport.Build([failure], "moved", _ => ["A", "B", "C", "D"]).Message);
        // Windows couldn't say who: the plain reason stays.
        Assert.Equal("It's in use by another program.", ProblemReport.Build([failure], "moved", _ => []).Message);
    }

    [Fact]
    public void Report_ManyFailuresListTheFirstFewAndCountTheRest()
    {
        var failures = Enumerable.Range(1, 8).Select(i => new OpFailure($@"C:\a\f{i}.txt", "Access is denied.")).ToList();
        var report = ProblemReport.Build(failures, "copied", _ => []);
        Assert.Equal("8 items couldn't be copied", report.Title);
        Assert.Equal(ProblemReport.MaxLines, report.Lines.Count);
        Assert.Equal(new ProblemLine("f1.txt", "Access is denied."), report.Lines[0]);
        Assert.Equal(3, report.More);
    }

    [Fact]
    public void Report_AFolderPathOrNoPathStillHasAName()
    {
        Assert.Equal("“Photos” couldn't be deleted", ProblemReport.Build([new OpFailure(@"C:\a\Photos\", "x")], "deleted", _ => []).Title);
        Assert.Equal("“An item” couldn't be deleted", ProblemReport.Build([new OpFailure("", "x")], "deleted", _ => []).Title);
    }

    [Theory]
    [InlineData(unchecked((int)0x80270027), true)]
    [InlineData(unchecked((int)0x80070020), true)]
    [InlineData(unchecked((int)0x80270021), false)]
    public void IsInUse_KnowsTheSharingViolations(int hr, bool expected) => Assert.Equal(expected, ShellErrors.IsInUse(hr));

    [Fact]
    public void LockingPrograms_NamesTheProcessHoldingAFile()
    {
        string file = Path.Combine(Path.GetTempPath(), "binder-locked-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(file, "x");
        try
        {
            Assert.Empty(LockingPrograms.For(file));
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.NotEmpty(LockingPrograms.For(file)); // this test process
            Assert.Empty(LockingPrograms.For(file + ".missing"));
            Assert.Empty(LockingPrograms.For(Path.GetTempPath())); // a folder: unknown
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ShellPrompts_FindsAVisibleWindowsDialogOfThisProcess()
    {
        Assert.Equal(0, ShellPrompts.Find());
        // A dialog-class window shown without taking focus, far off-screen: what a stock Windows prompt looks like.
        nint dialog = CreateWindowEx(0x08000000 /* WS_EX_NOACTIVATE */, "#32770", "test", 0x80000000 /* WS_POPUP */, -32000, -32000, 10, 10, 0, 0, 0, 0);
        Assert.NotEqual(0, dialog);
        try
        {
            Assert.Equal(0, ShellPrompts.Find()); // hidden: not a question anyone is being asked
            ShowWindow(dialog, 4 /* SW_SHOWNOACTIVATE */);
            Assert.Equal(dialog, ShellPrompts.Find());
        }
        finally { DestroyWindow(dialog); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    private static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
}

public class OperationTextTests
{
    [Theory]
    [InlineData("Moving", "Moved")]
    [InlineData("Copying", "Copied")]
    [InlineData("Deleting", "Deleted")]
    [InlineData("Renaming", "Renamed")]
    [InlineData("Extracting", "Extracted")]
    [InlineData("Compressing", "Compressed")]
    [InlineData("Rotating", "Rotated")]
    [InlineData("Restoring", "Restored")]
    [InlineData("Undoing", "Undid")]
    [InlineData("Redoing", "Redid")]
    [InlineData("Moving to Recycle Bin", "Moved to Recycle Bin")]
    [InlineData("Creating PDF", "Created PDF")]
    [InlineData("Creating folder", "Created folder")]
    public void Past_TurnsTheRunningVerbIntoAFinishedOne(string verb, string past) => Assert.Equal(past, OperationText.Past(verb));

    [Fact]
    public void Title_SaysWhatIsRunningAndThenWhatWasDone()
    {
        Assert.Equal("Moving 3 items…", OperationText.Title("Moving", "3 items", done: false));
        Assert.Equal("Moved 3 items", OperationText.Title("Moving", "3 items", done: true));
        Assert.Equal("Undoing…", OperationText.Title("Undoing", null, done: false));
        Assert.Equal("Undid", OperationText.Title("Undoing", null, done: true));
    }

    [Fact]
    public void Subject_NamesOneItemAndCountsSeveral()
    {
        Assert.Equal("“notes.txt”", OperationText.Subject([@"C:\a\notes.txt"]));
        Assert.Equal("“Photos”", OperationText.Subject([@"C:\a\Photos\"]));
        Assert.Equal("3 items", OperationText.Subject(["a", "b", "c"]));
        Assert.Null(OperationText.Subject([]));
    }
}

[Collection(DiskHeavy.Name)]
public class InUseFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingAFileAnotherHandleHolds_SaysItIsInUse(bool permanent)
    {
        string dir = Directory.CreateTempSubdirectory("binder-inuse").FullName;
        string file = Path.Combine(dir, "held.txt");
        File.WriteAllText(file, "x");
        try
        {
            OpResult result;
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                result = await ShellFileOperation.DeleteAsync([file], permanent, null, default);
            var failure = Assert.Single(result.Failures);
            Assert.True(File.Exists(file));
            Assert.Equal(file, failure.Path);
            Assert.True(failure.InUse, failure.Message);
            Assert.Equal("It's in use by another program.", failure.Message);
        }
        finally
        {
            if (!File.Exists(file)) await RecycleBin.PurgeAsync(file);
            Directory.Delete(dir, true);
        }
    }
}
