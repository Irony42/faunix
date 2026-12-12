using Guettor.Core.Naming;

namespace Guettor.Core.Tests;

public class VideoNameTests
{
    [Fact]
    public void Prefixes_the_filming_day()
    {
        Assert.Equal("2024-03-12_DSCF0004.AVI", VideoName.WithDate("DSCF0004.AVI", new DateTime(2024, 3, 12, 0, 41, 2)));
    }

    [Theory]
    [InlineData("2024-03-12_DSCF0004.AVI", true)]
    [InlineData("2022-01-03_DSCF0008 (2).AVI", true)]
    [InlineData("DSCF0004.AVI", false)]
    [InlineData("2025-03-01-dscf0004_whjA0V4g.avi", true)]
    [InlineData("2024-13-40_DSCF0004.AVI", false)]
    public void Recognises_a_dated_name(string name, bool dated)
    {
        Assert.Equal(dated, VideoName.HasDate(name));
    }

    [Fact]
    public void Replaces_the_date_and_keeps_the_rest()
    {
        Assert.Equal("2024-03-12_DSCF0004 (2).AVI",
            VideoName.ReplaceDate("2024-03-11_DSCF0004 (2).AVI", new DateTime(2024, 3, 12)));
    }

    [Theory]
    [InlineData("2022-01-03_DSCF0008 (2).AVI", "dscf0008.avi")]
    [InlineData("DSCF0008.AVI", "dscf0008.avi")]
    [InlineData("2024-03-11_DSCF0004.AVI", "dscf0004.avi")]
    public void The_original_key_ignores_date_suffix_and_case(string name, string key)
    {
        Assert.Equal(key, VideoName.OriginalKey(name));
    }

    [Fact]
    public void A_taken_name_gets_a_windows_style_suffix()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\R\a.AVI", @"D:\R\a (2).AVI" };

        Assert.Equal(@"D:\R\a (3).AVI", VideoName.FreePath(@"D:\R\a.AVI", taken.Contains));
        Assert.Equal(@"D:\R\b.AVI", VideoName.FreePath(@"D:\R\b.AVI", taken.Contains));
        Assert.Equal(@"D:\R\a (3).AVI", VideoName.FreePath(@"D:\R\a (2).AVI", taken.Contains));
    }

    [Fact]
    public void A_date_followed_by_a_dash_counts_as_a_date()
    {
        Assert.True(VideoName.HasDate("2025-03-01-dscf0004_whjA0V4g.avi"));
        Assert.Equal("2025-03-02_dscf0004_whjA0V4g.avi",
            VideoName.ReplaceDate("2025-03-01-dscf0004_whjA0V4g.avi", new DateTime(2025, 3, 2)));
        Assert.False(VideoName.HasDate("2025-03-01dscf0004.avi"));
    }
}