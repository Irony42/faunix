using Guettor.Core.Import;
using Guettor.Core.Library;
using Guettor.Core.Sorting;

namespace Guettor.Core.Tests;

public class CardCleanerTests
{
    [Fact]
    public async Task Only_videos_with_a_checked_copy_in_the_library_are_erased()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card", "DCIM", "100MEDIA");
        string copied = dir.Video(card, "DSCF0004.AVI", Fixtures.AfterMidnight2024, padding: 900);
        string notCopied = dir.Video(card, "DSCF0005.AVI", Fixtures.Night2022, padding: 800);
        var library = new VideoLibrary(dir.Sub("root"));
        await new Importer(NullJournal.Instance).RunAsync(
            ImportPlanner.Plan(card, LibraryIndex.Build(library), TimeSpan.Zero).Where(i => i.SourcePath == copied).ToList(),
            library.InboxPath);

        var plan = CardCleaner.Plan(card, LibraryIndex.Build(library));
        var (erased, failed) = CardCleaner.Erase(plan, NullJournal.Instance);

        Assert.Equal(copied, Assert.Single(plan).CardPath);
        Assert.Equal(1, erased);
        Assert.Empty(failed);
        Assert.False(File.Exists(copied));
        Assert.True(File.Exists(notCopied), "a video without a copy stays on the card");
    }

    [Fact]
    public void Same_name_and_size_but_other_bytes_is_not_a_copy()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        string video = dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 500);
        var library = new VideoLibrary(dir.Sub("root"));
        string other = dir.Video(dir.Sub("root", "Renard"), "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 500);
        var bytes = File.ReadAllBytes(other);
        bytes[^1] = 7; // the camera restarted its numbering: same name, same size, another video
        File.WriteAllBytes(other, bytes);

        Assert.Empty(CardCleaner.Plan(card, LibraryIndex.Build(library)));
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void A_copy_that_left_the_library_meanwhile_keeps_the_card_video()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        string video = dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 500);
        var library = new VideoLibrary(dir.Sub("root"));
        string copy = dir.Video(dir.Sub("root", "Renard"), "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 500);

        var plan = CardCleaner.Plan(card, LibraryIndex.Build(library));
        File.Delete(copy);
        var (erased, failed) = CardCleaner.Erase(plan, NullJournal.Instance);

        Assert.Equal(0, erased);
        Assert.Single(failed);
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void A_card_folder_inside_the_library_is_never_its_own_copy()
    {
        using var dir = new TempDir();
        var library = new VideoLibrary(dir.Sub("root"));
        string card = dir.Sub("root", "Renard");
        string video = dir.Video(card, "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 500);

        Assert.Empty(CardCleaner.Plan(card, LibraryIndex.Build(library)));
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void Same_name_size_head_and_tail_but_another_middle_is_not_a_copy()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        string video = dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 300_000);
        var library = new VideoLibrary(dir.Sub("root"));
        string other = dir.Video(dir.Sub("root", "Renard"), "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 300_000);
        var bytes = File.ReadAllBytes(other);
        bytes[bytes.Length / 2] = 1; // another clip after the numbering restarted: only the frames differ
        File.WriteAllBytes(other, bytes);

        Assert.Empty(CardCleaner.Plan(card, LibraryIndex.Build(library)));
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void One_library_copy_vouches_for_one_card_video_only()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 500);
        dir.Video(card, "DSCF0008 (2).AVI", Fixtures.Night2022, padding: 500);
        var library = new VideoLibrary(dir.Sub("root"));
        dir.Video(dir.Sub("root", "Renard"), "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 500);

        Assert.Single(CardCleaner.Plan(card, LibraryIndex.Build(library)));
    }

    [Fact]
    public void A_card_video_replaced_after_the_check_is_kept()
    {
        using var dir = new TempDir();
        string card = dir.Sub("card");
        string video = dir.Video(card, "DSCF0008.AVI", Fixtures.Night2022, padding: 500);
        var library = new VideoLibrary(dir.Sub("root"));
        dir.Video(dir.Sub("root", "Renard"), "2022-01-03_DSCF0008.AVI", Fixtures.Night2022, padding: 500);

        var plan = CardCleaner.Plan(card, LibraryIndex.Build(library));
        File.SetLastWriteTimeUtc(video, DateTime.UtcNow.AddMinutes(-5)); // another card in the same reader
        var (erased, kept) = CardCleaner.Erase(plan, NullJournal.Instance);

        Assert.Equal(0, erased);
        Assert.Single(kept);
        Assert.True(File.Exists(video));
    }
}