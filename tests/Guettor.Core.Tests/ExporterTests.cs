using Guettor.Core.Media;
using Guettor.Core.Sorting;

namespace Guettor.Core.Tests;

/// <summary>Runs the real ffmpeg when one is in PATH (skipped otherwise).</summary>
public class ExporterTests
{
    private static async Task<string> MakeClip(Ffmpeg ffmpeg, string folder)
    {
        string clip = Path.Combine(folder, "clip.avi");
        await ffmpeg.RunAsync(["-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-f", "lavfi", "-i",
            "testsrc=size=320x180:rate=30:duration=2", "-c:v", "mjpeg", clip]);
        return clip;
    }

    [Fact]
    public async Task Exports_a_clip_without_overwriting_and_leaves_no_part_file()
    {
        if (Ffmpeg.Locate() is not { } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        string clip = await MakeClip(ffmpeg, dir.Path);
        string wanted = Path.Combine(dir.Path, "Export", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(wanted)!);
        File.WriteAllText(wanted, "an earlier export");
        var progress = new List<double>();

        string done = await new Exporter(ffmpeg, NullJournal.Instance).RunAsync(
            new ExportOptions(clip, wanted, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1.5),
                Adjust: new ImageAdjust(20, 10, 1.5)),
            new Progress<double>(progress.Add));

        Assert.Equal(Path.Combine(dir.Path, "Export", "clip (2).mp4"), done);
        Assert.Equal("an earlier export", File.ReadAllText(wanted));
        Assert.True(new FileInfo(done).Length > 1000);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(wanted)!, "*.part"));
    }

    [Fact]
    public async Task A_failed_export_leaves_nothing()
    {
        if (Ffmpeg.Locate() is not { } ffmpeg)
        {
            return;
        }

        using var dir = new TempDir();
        string bogus = dir.Video(dir.Path, "bogus.avi");
        string wanted = Path.Combine(dir.Path, "out.mp4");

        await Assert.ThrowsAsync<FfmpegException>(() =>
            new Exporter(ffmpeg, NullJournal.Instance).RunAsync(new ExportOptions(bogus, wanted)));

        Assert.False(File.Exists(wanted));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.part"));
    }

    [Fact]
    public async Task An_end_before_the_start_is_refused()
    {
        var exporter = new Exporter(new Ffmpeg("missing.exe"), NullJournal.Instance);

        await Assert.ThrowsAsync<FfmpegException>(() => exporter.RunAsync(
            new ExportOptions("in.avi", "out.mp4", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(2))));
    }

    [Fact]
    public async Task A_missing_ffmpeg_is_an_ffmpeg_exception()
    {
        await Assert.ThrowsAsync<FfmpegException>(() => new Ffmpeg(@"C:\nope\ffmpeg.exe").RunAsync(["-version"]));
    }
}
