using Guettor.Core.Import;
using Guettor.Core.Library;
using Guettor.Core.Sorting;

namespace Guettor.Core.Tests;

public class ImportTests
{
    [Fact]
    public async Task Copies_new_videos_into_the_inbox_under_their_filming_day()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card", "DCIM", "100MEDIA");
        string video = dir.Video(card, "DSCF0004.AVI", Fixtures.AfterMidnight2024);
        File.SetLastWriteTime(video, new DateTime(2024, 3, 12, 0, 41, 2));
        var library = new VideoLibrary(dir.Sub("root"));

        var plan = ImportPlanner.Plan(card, LibraryIndex.Build(library), TimeSpan.Zero);
        var result = await new Importer(NullJournal.Instance).RunAsync(plan, library.InboxPath);

        // Filmed at 00:41: a UTC conversion would have said 2024-03-11.
        string expected = Path.Combine(library.InboxPath, "2024-03-12_DSCF0004.AVI");
        Assert.Equal([expected], result.Imported);
        Assert.Equal(File.ReadAllBytes(video), File.ReadAllBytes(expected));
        Assert.Equal(File.GetLastWriteTime(video), File.GetLastWriteTime(expected));
        Assert.True(File.Exists(video), "the card is never touched");
        Assert.Empty(Directory.GetFiles(library.InboxPath, "*.part"));
    }

    [Fact]
    public void A_video_already_sorted_is_not_imported_again_even_renamed()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 500);
        var library = new VideoLibrary(dir.Sub("root"));
        dir.Video(dir.Sub("root", "Renard"), "2022-01-03_DSCF0008 (2).AVI", Fixtures.Night2022, padding: 500);

        var item = Assert.Single(ImportPlanner.Plan(card, LibraryIndex.Build(library), TimeSpan.Zero));

        Assert.Equal(ImportState.AlreadyImported, item.State);
        Assert.EndsWith(@"Renard\2022-01-03_DSCF0008 (2).AVI", item.ExistingPath);
    }

    [Fact]
    public async Task Same_camera_name_but_another_video_gets_a_suffix()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 700);
        var library = new VideoLibrary(dir.Sub("root"));
        dir.Video(library.InboxPath, "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 500);

        var plan = ImportPlanner.Plan(card, LibraryIndex.Build(library), TimeSpan.Zero);
        Assert.Equal(ImportState.New, Assert.Single(plan).State);
        var result = await new Importer(NullJournal.Instance).RunAsync(plan, library.InboxPath);

        Assert.Equal([Path.Combine(library.InboxPath, "2022-01-03_DSCF0008 (2).AVI")], result.Imported);
    }

    [Fact]
    public void A_clock_offset_moves_the_date()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022);

        var item = Assert.Single(ImportPlanner.Plan(card, new LibraryIndex(), TimeSpan.FromDays(1799)));

        Assert.Equal("2026-12-07_DSCF0008.AVI", item.TargetName);
        Assert.Equal(new DateTime(2026, 12, 7, 23, 53, 43), item.Shot.Value);
    }

    [Fact]
    public void A_file_still_being_written_waits()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        string video = dir.Video(card, "DSCF0025.AVI", Fixtures.Night2022);
        using var writer = new FileStream(video, FileMode.Open, FileAccess.Write, FileShare.Read);

        Assert.Equal(ImportState.Busy, Assert.Single(ImportPlanner.Plan(card, new LibraryIndex(), TimeSpan.Zero)).State);
    }

    [Fact]
    public async Task A_failed_copy_leaves_nothing_behind()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        string video = dir.Video(card, "DSCF0001.AVI", Fixtures.Night2022);
        var plan = ImportPlanner.Plan(card, new LibraryIndex(), TimeSpan.Zero);
        File.Delete(video); // card pulled out

        var result = await new Importer(NullJournal.Instance).RunAsync(plan, dir.Sub("inbox"));

        Assert.Empty(result.Imported);
        Assert.Single(result.Failed);
        Assert.Empty(Directory.GetFiles(Path.Combine(dir.Path, "inbox")));
    }
}
