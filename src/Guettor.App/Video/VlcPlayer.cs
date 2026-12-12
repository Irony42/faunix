using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Guettor.Core.Media;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Guettor.App.Video;

/// <summary>
/// A LibVLC player that draws into a WPF <see cref="WriteableBitmap"/> instead of a native window: the
/// video is then an ordinary WPF image (rounded corners, fades, overlays, no airspace problem).
/// <para>
/// VLC decodes into one of two unmanaged buffers (BGRA, "RV32"); the display callback swaps them under a
/// lock; on each WPF frame, the newest buffer is copied into the bitmap under the same lock. VLC never
/// writes the buffer being copied.
/// </para>
/// All public members must be called on the UI thread.
/// </summary>
public sealed partial class VlcPlayer : ObservableObject, IDisposable
{
    private const int MaxWidth = 1920;

    private static LibVLC? vlc;

    private readonly MediaPlayer player;
    private readonly Dispatcher dispatcher;
    private readonly Lock frameLock = new();
    private readonly DispatcherTimer clock;

    // Kept in fields: VLC holds raw pointers to these delegates.
    private readonly MediaPlayer.LibVLCVideoFormatCb formatCb;
    private readonly MediaPlayer.LibVLCVideoCleanupCb cleanupCb;
    private readonly MediaPlayer.LibVLCVideoLockCb lockCb;
    private readonly MediaPlayer.LibVLCVideoDisplayCb displayCb;

    private nint front, back;
    private int width, height, stride;
    private volatile bool newFrame;
    private bool rendering;
    private Media? media;
    private ImageAdjust adjust = ImageAdjust.Neutral;
    private bool disposed;

    public VlcPlayer()
    {
        dispatcher = Dispatcher.CurrentDispatcher;
        vlc ??= CreateLibVlc();
        player = new MediaPlayer(vlc) { EnableHardwareDecoding = false };
        formatCb = OnFormat;
        cleanupCb = OnCleanup;
        lockCb = OnLock;
        displayCb = OnDisplay;
        player.SetVideoFormatCallbacks(formatCb, cleanupCb);
        player.SetVideoCallbacks(lockCb, null, displayCb);

        player.Playing += (_, _) => Post(() => IsPlaying = true);
        player.Paused += (_, _) => Post(() => IsPlaying = false);
        player.Stopped += (_, _) => Post(() => IsPlaying = false);
        player.Vout += (_, _) => Post(ApplyAdjust);
        player.EncounteredError += (_, _) => Post(() => Failed?.Invoke(Source));

        clock = new DispatcherTimer(DispatcherPriority.Render, dispatcher) { Interval = TimeSpan.FromMilliseconds(60) };
        clock.Tick += (_, _) => Poll();
        clock.Start();
    }

    /// <summary>The picture, recreated when the video size changes.</summary>
    [ObservableProperty]
    public partial WriteableBitmap? Frame { get; private set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; private set; }

    [ObservableProperty]
    public partial TimeSpan Position { get; private set; }

    [ObservableProperty]
    public partial TimeSpan Length { get; private set; }

    [ObservableProperty]
    public partial string? Source { get; private set; }

    [ObservableProperty]
    public partial bool HasPicture { get; private set; }

    public event Action<string?>? Failed;

    /// <summary>Raised on the UI thread when the first picture of a newly opened video is shown.</summary>
    public event Action? FirstFrame;

    public double Rate
    {
        get;
        set
        {
            field = value;
            player.SetRate((float)value);
            OnPropertyChanged();
        }
    } = 1;

    public bool Muted
    {
        get => player.Mute;
        set
        {
            player.Mute = value;
            OnPropertyChanged();
        }
    }

    public ImageAdjust Adjust
    {
        get => adjust;
        set
        {
            adjust = value.Clamped();
            ApplyAdjust();
            OnPropertyChanged();
        }
    }

    /// <summary>Opens and plays a video, looping. Opening another one releases the previous file.</summary>
    public void Open(string path, TimeSpan? start = null)
    {
        var old = media;
        media = new Media(vlc!, path, FromType.FromPath);
        media.AddOption(":input-repeat=65535");
        if (start is { } s && s > TimeSpan.Zero)
        {
            media.AddOption($":start-time={s.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        }

        Source = path;
        HasPicture = false;
        Position = TimeSpan.Zero;
        Length = AviHeader.Read(path).Duration ?? TimeSpan.Zero;
        player.Play(media);
        player.SetRate((float)Rate);
        old?.Dispose();
        // A frame of the previous video may still be waiting: it must not count as the new one's first.
        lock (frameLock)
        {
            newFrame = false;
        }
    }

    /// <summary>Stops and releases the file (needed before moving it).</summary>
    public void Close()
    {
        player.Stop();
        media?.Dispose();
        media = null;
        lock (frameLock)
        {
            newFrame = false;
        }

        Source = null;
        HasPicture = false;
        IsPlaying = false;
        Position = TimeSpan.Zero;
    }

    public void TogglePlay()
    {
        if (Source is null)
        {
            return;
        }

        if (player.State is VLCState.Ended or VLCState.Stopped)
        {
            Open(Source);
            return;
        }

        player.SetPause(player.IsPlaying);
    }

    public void Pause() => player.SetPause(true);

    public void Seek(TimeSpan to)
    {
        if (Length > TimeSpan.Zero)
        {
            to = TimeSpan.FromMilliseconds(Math.Clamp(to.TotalMilliseconds, 0, Length.TotalMilliseconds - 50));
        }

        player.Time = (long)to.TotalMilliseconds;
        Position = to;
    }

    /// <summary>The player's own clock, not the last value pushed to <see cref="Position"/>.</summary>
    public TimeSpan Now => Source is null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Max(0, player.Time));

    public void SeekBy(TimeSpan delta) => Seek(TimeSpan.FromMilliseconds(player.Time) + delta);

    /// <summary>One picture forward (or back: MJPEG frames are all key frames, so seeking is exact).</summary>
    public void Step(int direction)
    {
        if (player.IsPlaying)
        {
            player.SetPause(true);
        }

        if (direction > 0)
        {
            player.NextFrame();
        }
        else
        {
            float fps = player.Fps > 1 ? player.Fps : 30;
            Seek(TimeSpan.FromMilliseconds(player.Time - 1000.0 / fps));
        }
    }

    /// <summary>A frozen copy of the current picture (for animations).</summary>
    public BitmapSource? Snapshot()
    {
        if (Frame is null || !HasPicture)
        {
            return null;
        }

        var copy = Frame.Clone();
        copy.Freeze();
        return copy;
    }

    private void ApplyAdjust()
    {
        if (adjust.IsNeutral)
        {
            player.SetAdjustInt(VideoAdjustOption.Enable, 0);
            return;
        }

        var (b, c, g) = adjust.ToVlc();
        player.SetAdjustInt(VideoAdjustOption.Enable, 1);
        player.SetAdjustFloat(VideoAdjustOption.Brightness, b);
        player.SetAdjustFloat(VideoAdjustOption.Contrast, c);
        player.SetAdjustFloat(VideoAdjustOption.Gamma, g);
    }

    private void Poll()
    {
        if (Source is not null && player.IsPlaying)
        {
            Position = TimeSpan.FromMilliseconds(Math.Max(0, player.Time));
            long length = player.Length;
            if (length > 0)
            {
                Length = TimeSpan.FromMilliseconds(length);
            }
        }
    }

    private static LibVLC CreateLibVlc()
    {
        LibVLCSharp.Shared.Core.Initialize();
        return new LibVLC("--no-video-title-show", "--no-osd", "--no-snapshot-preview", "--quiet", "--no-stats");
    }

    private void Post(Action action)
    {
        if (!disposed)
        {
            dispatcher.BeginInvoke(action);
        }
    }

    // ---- VLC threads -------------------------------------------------------------------------------

    private uint OnFormat(ref nint opaque, nint chroma, ref uint w, ref uint h, ref uint pitches, ref uint lines)
    {
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
        if (w > MaxWidth)
        {
            h = (uint)Math.Round(h * (double)MaxWidth / w);
            w = MaxWidth;
        }

        lock (frameLock)
        {
            FreeBuffers();
            width = (int)w;
            height = (int)h;
            stride = width * 4;
            front = Marshal.AllocHGlobal(stride * height);
            back = Marshal.AllocHGlobal(stride * height);
            newFrame = false;
        }

        pitches = (uint)stride;
        lines = h;
        Post(EnsureBitmap);
        return 1;
    }

    private void OnCleanup(ref nint opaque)
    {
        // Buffers are kept until the next format or Dispose: a render may still be copying.
    }

    private nint OnLock(nint opaque, nint planes)
    {
        lock (frameLock)
        {
            Marshal.WriteIntPtr(planes, back);
        }

        return nint.Zero;
    }

    private void OnDisplay(nint opaque, nint picture)
    {
        lock (frameLock)
        {
            (front, back) = (back, front);
            newFrame = true;
        }
    }

    // ---- UI thread -------------------------------------------------------------------------------

    private void EnsureBitmap()
    {
        int w, h;
        lock (frameLock)
        {
            w = width;
            h = height;
        }

        if (w <= 0 || h <= 0)
        {
            return;
        }

        if (Frame is null || Frame.PixelWidth != w || Frame.PixelHeight != h)
        {
            Frame = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
        }

        if (!rendering)
        {
            CompositionTarget.Rendering += OnRendering;
            rendering = true;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!newFrame || Frame is null)
        {
            return;
        }

        lock (frameLock)
        {
            if (Frame.PixelWidth != width || Frame.PixelHeight != height || front == nint.Zero)
            {
                return;
            }

            Frame.WritePixels(new Int32Rect(0, 0, width, height), front, stride * height, stride);
            newFrame = false;
        }

        if (!HasPicture && Source is not null)
        {
            HasPicture = true;
            FirstFrame?.Invoke();
        }
    }

    private void FreeBuffers()
    {
        if (front != nint.Zero)
        {
            Marshal.FreeHGlobal(front);
        }

        if (back != nint.Zero)
        {
            Marshal.FreeHGlobal(back);
        }

        front = back = nint.Zero;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        clock.Stop();
        if (rendering)
        {
            CompositionTarget.Rendering -= OnRendering;
        }

        player.Stop();
        player.Dispose();
        media?.Dispose();
        lock (frameLock)
        {
            FreeBuffers();
        }
    }

    /// <summary>True when the LibVLC native files are present (they ship in the libvlc folder).</summary>
    public static bool IsAvailable() =>
        Directory.Exists(Path.Combine(AppContext.BaseDirectory, "libvlc"));
}
