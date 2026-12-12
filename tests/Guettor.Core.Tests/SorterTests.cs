using Guettor.Core.Sorting;

namespace Guettor.Core.Tests;

public class SorterTests
{
    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public void Recycle(string path)
        {
            Recycled.Add(path);
            File.Delete(path);
        }
    }

    private sealed class ListJournal : IJournal
    {
        public List<string> Lines { get; } = [];

        public void Write(string action, string from, string? to = null) => Lines.Add($"{action} {from} {to}");
    }

    [Fact]
    public void Moves_into_the_category_and_undoes()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Sub("A trier"), "2022-01-01_DSCF0003.AVI");
        string fox = Path.Combine(dir.Path, "Renard");
        var journal = new ListJournal();
        var sorter = new Sorter(new FakeBin(), journal);

        string moved = sorter.Move(video, fox);

        Assert.Equal(Path.Combine(fox, "2022-01-01_DSCF0003.AVI"), moved);
        Assert.False(File.Exists(video));
        var undone = sorter.Undo();
        Assert.Equal(video, undone!.CurrentPath);
        Assert.True(File.Exists(video));
        Assert.Equal(2, journal.Lines.Count);
    }

    [Fact]
    public void Never_overwrites_a_video_in_the_category()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Sub("A trier"), "2022-01-03_DSCF0008.AVI", padding: 10);
        string existing = dir.Video(dir.Sub("Renard"), "2022-01-03_DSCF0008.AVI", padding: 20);

        string moved = new Sorter(new FakeBin(), NullJournal.Instance).Move(video, Path.GetDirectoryName(existing)!);

        Assert.EndsWith("2022-01-03_DSCF0008 (2).AVI", moved);
        Assert.Equal(20, new FileInfo(existing).Length);
    }

    [Fact]
    public void Trash_is_deferred_until_out_of_the_undo_window()
    {
        using var dir = new TempDir();
        string inbox = dir.Sub("A trier");
        var bin = new FakeBin();
        var sorter = new Sorter(bin, NullJournal.Instance, undoDepth: 2);
        string a = dir.Video(inbox, "a.AVI"), b = dir.Video(inbox, "b.AVI"), c = dir.Video(inbox, "c.AVI");

        sorter.Trash(a);
        Assert.True(File.Exists(a));
        Assert.True(sorter.IsPendingTrash(a));
        sorter.Trash(b);
        sorter.Trash(c); // pushes a out of the window

        Assert.Equal([a], bin.Recycled);
        Assert.Equal(SortAction.Trash, sorter.Undo()!.Action);
        Assert.False(sorter.IsPendingTrash(c));
        Assert.True(File.Exists(c));

        Assert.Empty(sorter.Commit());
        Assert.Equal([a, b], bin.Recycled);
        Assert.Equal(0, sorter.UndoCount);
    }

    [Fact]
    public void A_recycle_failure_is_reported_not_thrown()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Sub("A trier"), "a.AVI");
        var sorter = new Sorter(new BrokenBin(), NullJournal.Instance);
        sorter.Trash(video);

        Assert.Equal([video], sorter.Commit());
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void Moving_to_the_folder_it_is_in_does_nothing()
    {
        using var dir = new TempDir();
        string fox = dir.Sub("Renard");
        string video = dir.Video(fox, "a.AVI");
        var sorter = new Sorter(new FakeBin(), NullJournal.Instance);

        Assert.Equal(video, sorter.Move(video, fox + "\\"));
        Assert.Equal(0, sorter.UndoCount);
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void An_undo_on_a_locked_file_can_be_retried()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Sub("A trier"), "a.AVI");
        var sorter = new Sorter(new FakeBin(), NullJournal.Instance);
        string moved = sorter.Move(video, dir.Sub("Renard"));

        using (new FileStream(moved, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => sorter.Undo());
        }

        Assert.Equal(1, sorter.UndoCount);
        Assert.Equal(video, sorter.Undo()!.CurrentPath);
    }

    [Fact]
    public void A_failed_eviction_is_reported()
    {
        using var dir = new TempDir();
        string inbox = dir.Sub("A trier");
        var sorter = new Sorter(new BrokenBin(), NullJournal.Instance, undoDepth: 1);
        var failures = new List<string>();
        sorter.RecycleFailed += (f, _) => failures.Add(f);
        string a = dir.Video(inbox, "a.AVI"), b = dir.Video(inbox, "b.AVI");

        sorter.Trash(a);
        sorter.Trash(b);

        Assert.Equal([a], failures);
        Assert.True(File.Exists(a));
    }

    private sealed class BrokenBin : IRecycleBin
    {
        public void Recycle(string path) => throw new IOException("locked");
    }
}
