using Guettor.Core.Media;

namespace Guettor.Core.Naming;

public enum ShotTimeSource
{
    /// <summary>Read from the camera's private header block: the real filming time.</summary>
    CameraHeader,

    /// <summary>The file's last-write time, used only when the header block is missing. Can be an hour off
    /// across daylight-saving changes and is lost when a tool rewrites the file.</summary>
    FileModified,

    /// <summary>The date at the start of the file name, when the header block is missing and the file's
    /// last-write time is on another day (the file was rewritten or copied by a tool that reset it).
    /// The time of day is unknown and set to midnight.</summary>
    FileName,
}

/// <summary>When a video was filmed, in local wall time, and where that came from.</summary>
public sealed record ShotTime(DateTime Value, ShotTimeSource Source)
{
    public bool IsReliable => Source == ShotTimeSource.CameraHeader;

    public ShotTime Shift(TimeSpan offset) => this with { Value = Value + offset };

    /// <summary>
    /// The filming time of a video file. Never converted to UTC: the camera's clock has no time zone,
    /// and a UTC conversion moved every video filmed between midnight and 2 a.m. to the previous day.
    /// </summary>
    public static ShotTime Of(string path) => From(AviHeader.Read(path), path);

    public static ShotTime From(AviHeaderInfo header, string path)
    {
        if (header.ShotTime is { } shot)
        {
            return new ShotTime(shot, ShotTimeSource.CameraHeader);
        }

        var modified = DateTime.SpecifyKind(File.GetLastWriteTime(path), DateTimeKind.Unspecified);
        return NameDate(Path.GetFileName(path)) is { } named && named != modified.Date
            ? new ShotTime(named, ShotTimeSource.FileName)
            : new ShotTime(modified, ShotTimeSource.FileModified);
    }

    /// <summary>A date at the start of a name, "2025-03-01_" or "2025-03-01-" (sites that re-encode
    /// videos change the separator).</summary>
    private static DateTime? NameDate(string name) =>
        name.Length > 11 && (name[10] == '_' || name[10] == '-')
        && DateTime.TryParseExact(name[..10], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var date)
            ? date
            : null;
}
