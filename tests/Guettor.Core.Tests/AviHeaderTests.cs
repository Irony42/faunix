using Guettor.Core.Media;
using Guettor.Core.Naming;

namespace Guettor.Core.Tests;

public class AviHeaderTests
{
    // Expected values checked against the time printed in the picture's band (night-2022 shows 23:53:48 at 5 s).
    [Theory]
    [InlineData(Fixtures.Night2022, 2022, 1, 3, 23, 53, 43)]
    [InlineData(Fixtures.AfterMidnight2024, 2024, 3, 12, 0, 41, 2)]
    [InlineData(Fixtures.Dst2024, 2024, 3, 29, 1, 37, 59)]
    public void Reads_the_filming_time_from_the_camera_block(string fixture, int y, int mo, int d, int h, int mi, int s)
    {
        var info = AviHeader.Parse(Fixtures.Bytes(fixture));

        Assert.Equal(new DateTime(y, mo, d, h, mi, s), info.ShotTime);
        Assert.Equal(DateTimeKind.Unspecified, info.ShotTime!.Value.Kind);
    }

    [Fact]
    public void Reads_duration_and_size_from_the_main_header()
    {
        var info = AviHeader.Parse(Fixtures.Bytes(Fixtures.Night2022));

        Assert.Equal(TimeSpan.FromSeconds(30), info.Duration);
        Assert.Equal(1920, info.Width);
        Assert.Equal(1080, info.Height);
    }

    [Fact]
    public void A_re_encoded_file_has_no_filming_time()
    {
        var info = AviHeader.Parse(Fixtures.Bytes(Fixtures.NoVendorChunk));

        Assert.Null(info.ShotTime);
        Assert.NotNull(info.Duration);
    }

    [Fact]
    public void Garbage_is_not_an_avi()
    {
        Assert.Equal(AviHeaderInfo.Empty, AviHeader.Parse("hello world, not a RIFF file"u8));
        Assert.Equal(AviHeaderInfo.Empty, AviHeader.Parse([]));
    }

    [Fact]
    public void An_impossible_date_is_ignored()
    {
        byte[] bytes = Fixtures.Bytes(Fixtures.Night2022);
        int at = bytes.AsSpan().IndexOf("Jeilin  CDVR"u8) + 12;
        bytes[at + 1] = 13; // month 13

        Assert.Null(AviHeader.Parse(bytes).ShotTime);
    }

    [Fact]
    public void The_file_dates_do_not_matter()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Path, "DSCF0008.AVI", Fixtures.Night2022);
        File.SetLastWriteTime(video, new DateTime(2030, 6, 1, 12, 0, 0));
        File.SetCreationTime(video, new DateTime(2031, 6, 1, 12, 0, 0));

        var shot = ShotTime.Of(video);

        Assert.Equal(ShotTimeSource.CameraHeader, shot.Source);
        Assert.Equal(new DateTime(2022, 1, 3, 23, 53, 43), shot.Value);
    }

    [Fact]
    public void Without_the_camera_block_the_last_write_time_is_used_in_local_time()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Path, "clip.avi", Fixtures.NoVendorChunk);
        File.SetLastWriteTime(video, new DateTime(2025, 3, 1, 0, 30, 0));

        var shot = ShotTime.Of(video);

        Assert.Equal(ShotTimeSource.FileModified, shot.Source);
        Assert.False(shot.IsReliable);
        Assert.Equal(new DateTime(2025, 3, 1, 0, 30, 0), shot.Value);
    }

    [Fact]
    public void Without_the_camera_block_a_date_in_the_name_wins_over_a_reset_file_date()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Path, "2025-03-01-dscf0004_whjA0V4g.avi", Fixtures.NoVendorChunk);
        File.SetLastWriteTime(video, new DateTime(2020, 5, 5, 12, 0, 0));

        var shot = ShotTime.Of(video);

        Assert.Equal(ShotTimeSource.FileName, shot.Source);
        Assert.False(shot.IsReliable);
        Assert.Equal(new DateTime(2025, 3, 1), shot.Value);
    }

    [Fact]
    public void Without_the_camera_block_the_file_date_is_kept_when_it_matches_the_name()
    {
        using var dir = new TempDir();
        string video = dir.Video(dir.Path, "2025-03-01_DSCF0004.avi", Fixtures.NoVendorChunk);
        File.SetLastWriteTime(video, new DateTime(2025, 3, 1, 20, 28, 0));

        Assert.Equal(new DateTime(2025, 3, 1, 20, 28, 0), ShotTime.Of(video).Value);
    }
}