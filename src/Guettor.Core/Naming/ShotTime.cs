using Guettor.Core.Media;

namespace Guettor.Core.Naming;

public enum ShotTimeSource
{
    /// <summary>Read from the camera's private header block: the real filming time.</summary>
    CameraHeader,

    /// <summary>The file's last-write time, used only when the header block is missing. Can be an hour off
    /// across daylight-saving changes and is lost when a tool rewrites the file.</summary>
    FileModified,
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

    public static ShotTime From(AviHeaderInfo header, string path) =>
        header.ShotTime is { } shot
            ? new ShotTime(shot, ShotTimeSource.CameraHeader)
            : new ShotTime(DateTime.SpecifyKind(File.GetLastWriteTime(path), DateTimeKind.Unspecified),
                ShotTimeSource.FileModified);
}
