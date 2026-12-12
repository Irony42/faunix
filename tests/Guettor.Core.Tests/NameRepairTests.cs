using Guettor.Core.Naming;
using Guettor.Core.Sorting;

namespace Guettor.Core.Tests;

public class NameRepairTests
{
    [Fact]
    public void Finds_the_utc_shifted_names_and_the_undated_ones_only()
    {
        using var dir = new TempDir();
        string badger = dir.Sub("Blaireau");
        string shifted = dir.Video(badger, "2024-03-11_DSCF0004.AVI", Fixtures.AfterMidnight2024);
        dir.Video(badger, "2024-03-12_DSCF0005.AVI", Fixtures.AfterMidnight2024); // already right
        dir.Video(badger, "2026-12-06_DSCF0008.AVI", Fixtures.Night2022); // clock corrected at import: left alone
        string undated = dir.Video(badger, "DSCF0008.AVI", Fixtures.Dst2024);
        dir.Video(badger, "2025-03-01_clip.avi", Fixtures.NoVendorChunk);

        var plan = NameRepair.Plan(Directory.GetFiles(badger));

        Assert.Equal(2, plan.Count);
        var fix = plan.Single(p => p.Path == shifted);
        Assert.Equal(RepairReason.PreviousDay, fix.Reason);
        Assert.Equal("2024-03-12_DSCF0004.AVI", fix.NewName);
        var add = plan.Single(p => p.Path == undated);
        Assert.Equal(RepairReason.MissingDate, add.Reason);
        Assert.Equal("2024-03-29_DSCF0008.AVI", add.NewName);
    }

    [Fact]
    public void Applies_without_overwriting()
    {
        using var dir = new TempDir();
        string badger = dir.Sub("Blaireau");
        string shifted = dir.Video(badger, "2024-03-11_DSCF0004.AVI", Fixtures.AfterMidnight2024);
        dir.Video(badger, "2024-03-12_DSCF0004.AVI", padding: 5);

        var renamed = NameRepair.Apply(NameRepair.Plan([shifted]), NullJournal.Instance).Renamed;

        Assert.Equal([Path.Combine(badger, "2024-03-12_DSCF0004 (2).AVI")], renamed);
    }
}
