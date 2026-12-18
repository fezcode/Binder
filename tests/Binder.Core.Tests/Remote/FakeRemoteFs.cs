using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

/// <summary>An in-memory SFTP server for tests: case-sensitive, can list hostile names, fail chosen paths, cut reads short.</summary>
public sealed class FakeRemoteFs : IRemoteFs
{
    private sealed class Node
    {
        public bool IsFolder;
        public string? LinkTarget;
        public byte[] Data = [];
        public DateTime Modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    }

    private readonly Dictionary<string, Node> nodes = new(StringComparer.Ordinal) { ["/"] = new Node { IsFolder = true } };
    private readonly Dictionary<string, List<RemoteItem>> extraListing = new(StringComparer.Ordinal);
    private readonly HashSet<string> failing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Bytes, Func<Exception>? Make)> throwAfter = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> reportedSize = new(StringComparer.Ordinal);

    public string HomePath { get; set; } = "/";
    /// <summary>Like an SFTP open with O_EXCL: creating over anything that exists fails.</summary>
    public bool ExclusiveCreate { get; set; } = true;
    public List<string> Calls { get; } = [];
    public bool Disposed { get; private set; }
    /// <summary>Called before every read chunk (lets a test cancel mid-file).</summary>
    public Action<string, long>? OnRead { get; set; }

    public FakeRemoteFs Folder(string path) { Ensure(Parent(path)); nodes[path] = new Node { IsFolder = true }; return this; }
    public FakeRemoteFs File(string path, byte[] data, DateTime? modifiedUtc = null)
    {
        Ensure(Parent(path));
        nodes[path] = new Node { Data = data, Modified = modifiedUtc ?? new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) };
        return this;
    }
    public FakeRemoteFs File(string path, int bytes) => File(path, Enumerable.Range(0, bytes).Select(i => (byte)(i * 7)).ToArray());
    public FakeRemoteFs Link(string path, string target) { Ensure(Parent(path)); nodes[path] = new Node { LinkTarget = target }; return this; }
    /// <summary>A listing entry with no node behind it (hostile names like "..", "a/b").</summary>
    public FakeRemoteFs ListExtra(string folder, RemoteItem item) { (extraListing.TryGetValue(folder, out var l) ? l : extraListing[folder] = []).Add(item); return this; }
    public FakeRemoteFs FailOn(string path) { failing.Add(path); return this; }
    public FakeRemoteFs ThrowAfterBytes(string path, long n, Func<Exception>? make = null) { throwAfter[path] = (n, make); return this; }
    /// <summary>The listing reports this size whatever the content is.</summary>
    public FakeRemoteFs ReportSize(string path, long n) { reportedSize[path] = n; return this; }

    public bool Exists(string path) => nodes.ContainsKey(path);
    public byte[] Data(string path) => nodes[path].Data;
    public DateTime ModifiedOf(string path) => nodes[path].Modified;
    public IEnumerable<string> AllPaths => nodes.Keys;

    private static string Parent(string path) { int i = path.LastIndexOf('/'); return i <= 0 ? "/" : path[..i]; }
    private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];
    private void Ensure(string folder)
    {
        if (nodes.ContainsKey(folder)) return;
        Ensure(Parent(folder));
        nodes[folder] = new Node { IsFolder = true };
    }
    private void Check(string op, string path)
    {
        Calls.Add($"{op} {path}");
        if (failing.Contains(path)) throw new RemoteException($"Permission denied: {path}");
    }
    private Node Resolve(Node n) => n.LinkTarget is { } t && nodes.TryGetValue(t, out var target) ? target : n;
    private IEnumerable<string> ChildrenOf(string folder) =>
        nodes.Keys.Where(p => p != "/" && Parent(p) == folder).OrderBy(p => p, StringComparer.Ordinal);

    private RemoteItem Item(string path)
    {
        var n = nodes[path];
        var r = Resolve(n);
        return new RemoteItem(Name(path), n.LinkTarget is null && n.IsFolder, n.LinkTarget is not null, r.IsFolder ? 0 : reportedSize.GetValueOrDefault(path, r.Data.Length), n.Modified);
    }

    public Task<IReadOnlyList<RemoteItem>> ListAsync(string path, CancellationToken ct)
    {
        Check("list", path);
        if (!nodes.TryGetValue(path, out var n) || !Resolve(n).IsFolder) throw new RemoteMissingException($"No such folder: {path}");
        string real = n.LinkTarget ?? path;
        var items = ChildrenOf(real).Select(Item).ToList();
        if (extraListing.TryGetValue(path, out var extra)) items.AddRange(extra);
        return Task.FromResult<IReadOnlyList<RemoteItem>>(items);
    }

    public Task<RemoteItem?> StatAsync(string path, CancellationToken ct)
    {
        Check("stat", path);
        if (!nodes.TryGetValue(path, out var n)) return Task.FromResult<RemoteItem?>(null);
        if (n.LinkTarget is not null && !nodes.ContainsKey(n.LinkTarget)) return Task.FromResult<RemoteItem?>(null);
        var r = Resolve(n);
        return Task.FromResult<RemoteItem?>(new RemoteItem(Name(path), r.IsFolder, false, r.IsFolder ? 0 : r.Data.Length, r.Modified));
    }

    public Task<Stream> OpenReadAsync(string path, CancellationToken ct)
    {
        Check("read", path);
        if (!nodes.TryGetValue(path, out var n) || Resolve(n).IsFolder) throw new RemoteMissingException($"No such file: {path}");
        var cut = throwAfter.TryGetValue(path, out var limit) ? limit : (long.MaxValue, null);
        return Task.FromResult<Stream>(new ReadStream(this, path, Resolve(n).Data, cut.Item1, cut.Item2));
    }

    public Task<Stream> CreateAsync(string path, CancellationToken ct)
    {
        Check("create", path);
        if (!nodes.TryGetValue(Parent(path), out var p) || !p.IsFolder) throw new RemoteMissingException($"No such folder: {Parent(path)}");
        if (nodes.TryGetValue(path, out var existing) && existing.IsFolder) throw new RemoteException($"Is a folder: {path}");
        if (existing is not null && ExclusiveCreate) throw new RemoteException($"Already exists: {path}");
        var node = nodes[path] = new Node();
        return Task.FromResult<Stream>(new WriteStream(node));
    }

    public async Task UploadAsync(Stream source, string path, Action<long> progress, CancellationToken ct)
    {
        Check("upload", path);
        if (!nodes.TryGetValue(Parent(path), out var p) || !p.IsFolder) throw new RemoteMissingException($"No such folder: {Parent(path)}");
        if (nodes.ContainsKey(path) && ExclusiveCreate) throw new RemoteException($"Already exists: {path}");
        var node = nodes[path] = new Node();
        var data = new MemoryStream();
        var buffer = new byte[256 * 1024];
        int n;
        while ((n = await source.ReadAsync(buffer, ct)) > 0)
        {
            data.Write(buffer, 0, n);
            node.Data = data.ToArray();
            progress(data.Length);
            ct.ThrowIfCancellationRequested();
        }
    }

    public Task RenameAsync(string from, string to, CancellationToken ct)
    {
        Check("rename", from);
        if (!nodes.ContainsKey(from)) throw new RemoteMissingException($"No such file: {from}");
        if (nodes.ContainsKey(to)) throw new RemoteException($"Already exists: {to}");
        foreach (var key in nodes.Keys.Where(k => k == from || k.StartsWith(from + "/", StringComparison.Ordinal)).ToList())
        {
            var n = nodes[key];
            nodes.Remove(key);
            nodes[to + key[from.Length..]] = n;
        }
        return Task.CompletedTask;
    }

    public Task DeleteFileAsync(string path, CancellationToken ct)
    {
        Check("delete", path);
        if (!nodes.TryGetValue(path, out var n)) throw new RemoteMissingException($"No such file: {path}");
        if (n.IsFolder && n.LinkTarget is null) throw new RemoteException($"Is a folder: {path}");
        nodes.Remove(path);
        return Task.CompletedTask;
    }

    public Task DeleteFolderAsync(string path, CancellationToken ct)
    {
        Check("rmdir", path);
        if (!nodes.TryGetValue(path, out var n) || !n.IsFolder) throw new RemoteMissingException($"No such folder: {path}");
        if (ChildrenOf(path).Any()) throw new RemoteException($"Folder not empty: {path}");
        nodes.Remove(path);
        return Task.CompletedTask;
    }

    public Task CreateFolderAsync(string path, CancellationToken ct)
    {
        Check("mkdir", path);
        if (nodes.ContainsKey(path)) throw new RemoteException($"Already exists: {path}");
        if (!nodes.TryGetValue(Parent(path), out var p) || !p.IsFolder) throw new RemoteMissingException($"No such folder: {Parent(path)}");
        nodes[path] = new Node { IsFolder = true };
        return Task.CompletedTask;
    }

    public Task SetModifiedAsync(string path, DateTime modifiedUtc, CancellationToken ct)
    {
        Check("touch", path);
        nodes[path].Modified = modifiedUtc;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }

    private sealed class ReadStream(FakeRemoteFs fs, string path, byte[] data, long limit, Func<Exception>? make) : MemoryStream(data, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            fs.OnRead?.Invoke(path, Position);
            if (Position >= limit) throw make?.Invoke() ?? new RemoteException($"The connection was lost reading {path}");
            return base.Read(buffer, offset, (int)Math.Min(count, Math.Max(1, limit - Position)));
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(Read(buffer, offset, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var temp = new byte[buffer.Length];
            int n = Read(temp, 0, temp.Length);
            temp.AsSpan(0, n).CopyTo(buffer.Span);
            return ValueTask.FromResult(n);
        }
    }

    private sealed class WriteStream(Node node) : MemoryStream
    {
        protected override void Dispose(bool disposing) { node.Data = ToArray(); base.Dispose(disposing); }
    }
}
