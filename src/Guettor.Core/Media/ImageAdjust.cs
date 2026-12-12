using System.Globalization;

namespace Guettor.Core.Media;

/// <summary>
/// Picture settings to spot barely visible animals. Brightness and contrast go from -100 to +100
/// (0 = untouched); gamma from 0.2 to 5 (1 = untouched, above 1 lifts the shadows).
/// </summary>
public sealed record ImageAdjust(double Brightness = 0, double Contrast = 0, double Gamma = 1)
{
    public const double MinLevel = -100, MaxLevel = 100, MinGamma = 0.2, MaxGamma = 5;

    public static readonly ImageAdjust Neutral = new();

    public bool IsNeutral => Brightness == 0 && Contrast == 0 && Math.Abs(Gamma - 1) < 1e-9;

    public ImageAdjust Clamped() => new(
        Math.Clamp(Brightness, MinLevel, MaxLevel),
        Math.Clamp(Contrast, MinLevel, MaxLevel),
        Math.Clamp(Gamma, MinGamma, MaxGamma));

    /// <summary>Values for VLC's "adjust" filter: brightness and contrast 0..2 (1 neutral), gamma as is.</summary>
    public (float Brightness, float Contrast, float Gamma) ToVlc()
    {
        var c = Clamped();
        return ((float)(1 + c.Brightness / 100), (float)(1 + c.Contrast / 100), (float)c.Gamma);
    }

    /// <summary>
    /// The same transformation for ffmpeg, so an export looks like the player. VLC 3's adjust filter
    /// (FilterPlanar, 8-bit, the path of the camera's planar MJPEG) maps each luma value y (0-255) as
    /// <c>gamma(clip(lum + cont·y/256))</c> with <c>cont = round(255·contrast)</c>,
    /// <c>lum = round(255·(brightness - 1)) + 128 - cont/2</c> and <c>gamma(v) = 255·(v/255)^(1/gamma)</c>,
    /// all integer maths but the gamma; chroma is untouched at neutral saturation. This writes that
    /// formula as an ffmpeg <c>lutyuv</c>.
    /// </summary>
    public string ToFfmpegFilter()
    {
        var (b, c, g) = ToVlc();
        int cont = (int)MathF.Round(c * 255, MidpointRounding.AwayFromZero);
        int lum = (int)MathF.Round((b - 1) * 255, MidpointRounding.AwayFromZero) + 128 - cont / 2;
        string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        return $"lutyuv=y='clip(pow(clip({lum}+trunc({cont}*val/256),0,255)/255,{F(1 / g)})*255,0,255)'";
    }
}
