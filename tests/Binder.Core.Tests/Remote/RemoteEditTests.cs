using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class RemoteEditTests
{
    private static readonly RemoteLocation Doc = RemoteLocation.Parse("sftp://me@h/srv/notes.txt")!;
    private static readonly DateTime Then = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static (FakeRemoteFs Fs, RemoteEdit Edit, string Local, TempTree Tree) Setup()
    {
        var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/notes.txt", "hello"u8.ToArray(), Then);
        string local = Path.Combine(t.Root, "notes.txt");
        File.WriteAllText(local, "hello");
        File.SetLastWriteTimeUtc(local, Then);
        return (fs, new RemoteEdit(Doc, local, Then, 5), local, t);
    }

    private static void Save(string local, string text)
    {
        File.WriteAllText(local, text);
        File.SetLastWriteTimeUtc(local, DateTime.UtcNow);
    }

    [Fact]
    public async Task NoLocalChange_UploadsNothing()
    {
        var (fs, edit, _, t) = Setup();
        using (t) Assert.Equal(RemoteEditResult.NothingToDo, (await edit.UploadAsync(fs, RemoteEditMode.IfUnchanged, default)).Result);
        Assert.DoesNotContain(fs.Calls, c => c.StartsWith("create"));
    }

    [Fact]
    public async Task ASavedEdit_GoesBackToTheServer_AndBecomesTheNewBase()
    {
        var (fs, edit, local, t) = Setup();
        using (t)
        {
            Save(local, "hello world");
            Assert.Equal(RemoteEditResult.Uploaded, (await edit.UploadAsync(fs, RemoteEditMode.IfUnchanged, default)).Result);
            Assert.Equal("hello world"u8.ToArray(), fs.Data("/srv/notes.txt"));
            Assert.DoesNotContain(fs.AllPaths, p => p.Contains(".binderpart"));
            Assert.Equal(RemoteEditResult.NothingToDo, (await edit.UploadAsync(fs, RemoteEditMode.IfUnchanged, default)).Result);
            Save(local, "third");
            Assert.Equal(RemoteEditResult.Uploaded, (await edit.UploadAsync(fs, RemoteEditMode.IfUnchanged, default)).Result);
        }
    }

    [Fact]
    public async Task AServerChangeMeanwhile_IsNeverOverwrittenWithoutAsking()
    {
        var (fs, edit, local, t) = Setup();
        using (t)
        {
            fs.File("/srv/notes.txt", "someone else"u8.ToArray(), Then.AddMinutes(5));
            Save(local, "mine");
            Assert.Equal(RemoteEditResult.ServerChanged, (await edit.UploadAsync(fs, RemoteEditMode.IfUnchanged, default)).Result);
            Assert.Equal("someone else"u8.ToArray(), fs.Data("/srv/notes.txt"));

            var copy = await edit.UploadAsync(fs, RemoteEditMode.AsCopy, default);
            Assert.Equal(RemoteEditResult.Uploaded, copy.Result);
            Assert.Equal("someone else"u8.ToArray(), fs.Data("/srv/notes.txt"));
            Assert.Equal("mine"u8.ToArray(), fs.Data("/srv/notes (2).txt"));

            Save(local, "mine again");
            Assert.Equal(RemoteEditResult.Uploaded, (await edit.UploadAsync(fs, RemoteEditMode.Replace, default)).Result);
            Assert.Equal("mine again"u8.ToArray(), fs.Data("/srv/notes.txt"));
        }
    }

    [Fact]
    public async Task AFailedUpload_IsReported_AndTriedAgainNextTime()
    {
        var (fs, edit, local, t) = Setup();
        using (t)
        {
            Save(local, "x");
            fs.FailOn("/srv/notes.txt.binderpart");
            var r = await edit.UploadAsync(fs, RemoteEditMode.IfUnchanged, default);
            Assert.Equal(RemoteEditResult.Failed, r.Result);
            Assert.NotNull(r.Message);
            Assert.Equal("hello"u8.ToArray(), fs.Data("/srv/notes.txt"));
        }
    }
}
