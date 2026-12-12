using System.Diagnostics;
using System.Globalization;

namespace Guettor.Core.Media;

public enum ExportQuality
{
    /// <summary>1080p, H.264 CRF 20: to keep (about 100 MB per minute on these videos).</summary>
    Faithful,

    /// <summary>720p, H.264 CRF 24: to send by message (about 14 MB per minute).</summary>
    Compact,
}

public sealed record ExportOptions(
    string Source,
    string Output,
    TimeSpan? Start = null,
    TimeSpan? End = null,
    ExportQuality Quality = ExportQuality.Faithful,
    bool KeepAudio = true,
    ImageAdjust? Adjust = null);

/// <summary>Builds ffmpeg command lines. Pure, so every option is unit-tested.</summary>
public static class FfmpegArgs
{
    public static IReadOnlyList<string> Export(ExportOptions o)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y" };
        if (o.Start is { } start && start > TimeSpan.Zero)
        {
            args.AddRange(["-ss", Seconds(start)]);
        }

        if (o.End is { } end)
        {
            args.AddRange(["-to", Seconds(end)]);
        }

        args.AddRange(["-i", o.Source]);

        var filters = new List<string>();
        if (o.Adjust is { IsNeutral: false } adjust)
        {
            filters.Add(adjust.ToFfmpegFilter());
        }

        if (o.Quality == ExportQuality.Compact)
        {
            filters.Add("scale=-2:720");
        }

        if (filters.Count > 0)
        {
            args.AddRange(["-vf", string.Join(',', filters)]);
        }

        args.AddRange(["-c:v", "libx264", "-preset", "medium",
            "-crf", o.Quality == ExportQuality.Compact ? "24" : "20",
            // The camera's MJPEG is yuvj422p, which phones and messaging apps play badly.
            "-pix_fmt", "yuv420p"]);
        if (o.KeepAudio)
        {
            args.AddRange(["-c:a", "aac", "-b:a", o.Quality == ExportQuality.Compact ? "64k" : "96k"]);
        }
        else
        {
            args.Add("-an");
        }

        // -f mp4: the output is a temporary ".part" file whose extension says nothing.
        args.AddRange(["-movflags", "+faststart", "-progress", "pipe:1", "-nostats", "-f", "mp4", o.Output]);
        return args;
    }

    /// <summary>One frame as a JPEG (thumbnail or still capture).</summary>
    public static IReadOnlyList<string> Frame(string source, TimeSpan at, string output, int? width = null,
        ImageAdjust? adjust = null, int quality = 3)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error",
            "-ss", Seconds(at), "-i", source, "-frames:v", "1" };
        var filters = new List<string>();
        if (adjust is { IsNeutral: false })
        {
            filters.Add(adjust.ToFfmpegFilter());
        }

        if (width is { } w)
        {
            filters.Add($"scale={w}:-2");
        }

        if (filters.Count > 0)
        {
            args.AddRange(["-vf", string.Join(',', filters)]);
        }

        args.AddRange(["-q:v", quality.ToString(CultureInfo.InvariantCulture), output]);
        return args;
    }

    public static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Reads an <c>out_time_us=</c> / <c>out_time_ms=</c> line of <c>-progress</c> output (both are µs).</summary>
    public static TimeSpan? ParseProgress(string line)
    {
        foreach (string prefix in (string[])["out_time_us=", "out_time_ms="])
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long us)
                && us >= 0)
            {
                return TimeSpan.FromTicks(us * 10);
            }
        }

        return null;
    }
}

/// <summary>Finds and runs ffmpeg.exe.</summary>
public sealed class Ffmpeg(string executable)
{
    public string Executable { get; } = executable;

    /// <summary>
    /// <paramref name="configured"/> if set, else <c>ffmpeg\ffmpeg.exe</c> or <c>ffmpeg.exe</c> next to the
    /// app, else the first <c>ffmpeg.exe</c> in PATH. Null when none exists.
    /// </summary>
    public static Ffmpeg? Locate(string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return File.Exists(configured) ? new Ffmpeg(configured) : null;
        }

        string baseDir = AppContext.BaseDirectory;
        foreach (string candidate in (string[])[Path.Combine(baseDir, "ffmpeg", "ffmpeg.exe"), Path.Combine(baseDir, "ffmpeg.exe")])
        {
            if (File.Exists(candidate))
            {
                return new Ffmpeg(candidate);
            }
        }

        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim().Trim('"'), "ffmpeg.exe");
                if (dir.Length > 0 && File.Exists(candidate))
                {
                    return new Ffmpeg(candidate);
                }
            }
            catch (ArgumentException)
            {
                // malformed PATH entry
            }
        }

        return null;
    }

    /// <summary>
    /// Runs ffmpeg; reports progress 0..1 from <c>-progress pipe:1</c> when <paramref name="duration"/> is known.
    /// Throws <see cref="FfmpegException"/> with ffmpeg's last error lines on failure; kills it on cancel.
    /// </summary>
    public async Task RunAsync(IReadOnlyList<string> args, TimeSpan? duration = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var psi = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        var errors = new Queue<string>();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (errors)
            {
                errors.Enqueue(e.Data);
                while (errors.Count > 12)
                {
                    errors.Dequeue();
                }
            }
        };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null || progress is null || duration is not { TotalSeconds: > 0 } d)
            {
                return;
            }

            if (FfmpegArgs.ParseProgress(e.Data) is { } t)
            {
                progress.Report(Math.Clamp(t / d, 0, 1));
            }
        };

        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new FfmpegException($"Impossible de lancer ffmpeg ({Executable}) : {e.Message}");
        }

        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        try
        {
            await process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                // Until it has exited it still holds the output file, which the caller then deletes.
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            }
            catch (InvalidOperationException)
            {
                // already gone
            }
            catch (TimeoutException)
            {
                // left to Windows; the caller's cleanup may then leave the .part behind
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            string tail;
            lock (errors)
            {
                tail = string.Join(Environment.NewLine, errors);
            }

            throw new FfmpegException($"ffmpeg a échoué (code {process.ExitCode}).{Environment.NewLine}{tail}");
        }

        progress?.Report(1);
    }
}

public sealed class FfmpegException(string message) : Exception(message);
