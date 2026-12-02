namespace Binder.Core.Tests;

/// <summary>
/// Tests that create or watch many files on the system drive. FolderWatcher watches whole drive roots, so
/// these must not run alongside each other: one test's 10,000 files would flood another's watcher.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DiskHeavy
{
    public const string Name = "Disk-heavy";
}
