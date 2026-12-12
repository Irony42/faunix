using Guettor.Core.Library;
using Guettor.Core.Media;
using Guettor.Core.Settings;

namespace Guettor.Core.Tests;

public class MediaTests
{
    [Fact]
    public void Export_args_for_a_faithful_clip_with_picture_settings()
    {
        var args = FfmpegArgs.Export(new ExportOptions(@"D:\in.AVI", @"D:\out.mp4",
            TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(31.5), ExportQuality.Faithful, true, new ImageAdjust(35, 30, 1.8)));

        string line = string.Join(' ', args);
        Assert.Contains("-ss 9 -to 31.5 -i D:\\in.AVI", line);
        Assert.Contains("-vf lutyuv=", line);
        Assert.Contains("-crf 20", line);
        Assert.Contains("-pix_fmt yuv420p", line);
        Assert.Contains("-c:a aac", line);
        Assert.EndsWith("D:\\out.mp4", line);
    }

    [Fact]
    public void Export_args_for_a_compact_silent_whole_video()
    {
        var args = FfmpegArgs.Export(new ExportOptions("in.AVI", "out.mp4", Quality: ExportQuality.Compact, KeepAudio: false));

        string line = string.Join(' ', args);
        Assert.DoesNotContain("-ss", line);
        Assert.Contains("-vf scale=-2:720", line);
        Assert.Contains("-crf 24", line);
        Assert.Contains("-an", line);
    }

    [Fact]
    public void Neutral_settings_add_no_filter()
    {
        var args = FfmpegArgs.Export(new ExportOptions("in.AVI", "out.mp4", Adjust: ImageAdjust.Neutral));

        Assert.DoesNotContain("-vf", args);
    }

    [Fact]
    public void Adjust_maps_to_vlc_ranges()
    {
        Assert.Equal((1.35f, 1.3f, 1.8f), new ImageAdjust(35, 30, 1.8).ToVlc());
        Assert.Equal((2f, 0f, 5f), new ImageAdjust(500, -500, 50).ToVlc());
    }

    [Fact]
    public void Adjust_filter_follows_vlc_integer_maths()
    {
        // contrast 1.3 → cont = 332; brightness 1.35 → lum = 89 + 128 - 166 = 51
        Assert.Equal("lutyuv=y='clip(pow(clip(51+trunc(332*val/256),0,255)/255,0.555556)*255,0,255)'",
            new ImageAdjust(35, 30, 1.8).ToFfmpegFilter());
    }

    [Theory]
    [InlineData("out_time_us=12500000", 12.5)]
    [InlineData("out_time_ms=1000000", 1.0)]
    [InlineData("frame=12", null)]
    [InlineData("out_time_us=N/A", null)]
    public void Parses_ffmpeg_progress(string line, double? seconds)
    {
        Assert.Equal(seconds is null ? null : TimeSpan.FromSeconds(seconds.Value), FfmpegArgs.ParseProgress(line));
    }

    [Fact]
    public void Frame_args_scale_and_adjust()
    {
        string line = string.Join(' ', FfmpegArgs.Frame("in.AVI", TimeSpan.FromSeconds(2), "t.jpg", 400, new ImageAdjust(10, 0, 1)));

        Assert.Contains("-ss 2 -i in.AVI -frames:v 1 -vf lutyuv=", line);
        Assert.Contains(",scale=400:-2", line);
    }

    [Fact]
    public void Shortcuts_digits_for_the_fullest_then_stable_letters()
    {
        var cats = new List<Category>
        {
            new("Renard", "", 153), new("Chevreuil", "", 76), new("Blaireau", "", 64), new("Chat", "", 48),
            new("Oiseau", "", 38), new("Fouine", "", 32), new("Lièvre", "", 29), new("Faisan", "", 13),
            new("Rongeur", "", 13), new("Tracteur", "", 13), new("Sanglier", "", 12), new("Hérisson", "", 9),
        };

        var first = ShortcutAssigner.Assign(cats, new Dictionary<string, string>());

        Assert.Equal("1", first["Renard"]);
        Assert.Equal("9", first["Rongeur"]); // Faisan and Rongeur tie: alphabetical
        Assert.Equal("T", first["Tracteur"]);
        Assert.Equal("S", first["Sanglier"]);
        Assert.Equal("H", first["Hérisson"]);
        Assert.Equal(first.Count, first.Values.Distinct().Count());

        var again = ShortcutAssigner.Assign([.. cats, new("Hibou", "", 400)], first);
        Assert.Equal("1", again["Renard"]);
        Assert.Equal("U", again["Hibou"]); // H taken, I B O reserved
        Assert.DoesNotContain(again["Hibou"], ShortcutAssigner.Reserved);
        Assert.Equal(again.Count, again.Values.Distinct().Count());
    }
}
