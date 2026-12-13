using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Faunix.App.Infrastructure;
using Faunix.App.Video;
using Faunix.Core.Media;
using Faunix.Core.Settings;

namespace Faunix.App.Controls;

/// <summary>
/// The video with its transport bar and picture settings. Owns one <see cref="VlcPlayer"/>; the host opens
/// and closes videos and forwards keys it does not use itself.
/// </summary>
public partial class PlayerView : UserControl
{
    private static readonly double[] Speeds = [0.5, 1, 2, 4];
    private bool seeking;
    private bool syncingSliders;

    public PlayerView()
    {
        InitializeComponent();
        Player = new VlcPlayer();
        Player.PropertyChanged += OnPlayerChanged;
        Player.FirstFrame += OnFirstFrame;
        Player.Failed += OnFailed;
        Player.Muted = AppServices.Current.Settings.Muted;
        Player.Rate = AppServices.Current.Settings.PlaybackRate is > 0 and <= 4 and var rate ? rate : 1;
        MuteToggle.IsChecked = !Player.Muted;
        MuteToggle.Content = Player.Muted ? "" : "";
        PresetList.ItemsSource = AppServices.Current.Settings.Presets;
        Loaded += (_, _) => SelectSpeed(Player.Rate, animate: false);
        SizeChanged += (_, _) => SelectSpeed(Player.Rate, animate: false);
    }

    public VlcPlayer Player { get; }

    /// <summary>The picture element (for flying animations).</summary>
    public FrameworkElement StageElement => Stage;

    public object? Overlay
    {
        get => OverlayHost.Content;
        set => OverlayHost.Content = value;
    }

    public bool KeepAdjust => KeepToggle.IsChecked == true;

    /// <summary>
    /// A narrow player (the explorer's preview): no frame-step buttons, speed chips nor export button (the
    /// explorer's selection bar exports), so the seek bar keeps room.
    /// </summary>
    public bool Compact
    {
        get => StepButtons.Visibility != Visibility.Visible;
        set
        {
            var v = value ? Visibility.Collapsed : Visibility.Visible;
            StepButtons.Visibility = v;
            SpeedBox.Visibility = v;
            ExportButton.Visibility = v;
        }
    }

    private TimeSpan? markIn;
    private TimeSpan? markOut;

    /// <summary>Everything the export sheet needs from this player, or null when nothing is open.</summary>
    public ExportRequest? ExportRequest() => Player.Source is null
        ? null
        : new ExportRequest(Player.Source, Player.Now, Player.Length > TimeSpan.Zero ? Player.Length : null,
            markIn, markOut, Player.Adjust, Player.Snapshot());

    private void SetMarks(TimeSpan? start, TimeSpan? end)
    {
        markIn = start;
        markOut = end;
        UpdateMarks();
    }

    private void UpdateMarks()
    {
        double length = Player.Length.TotalSeconds;
        if ((markIn is null && markOut is null) || length <= 0)
        {
            MarkBand.Visibility = Visibility.Collapsed;
            return;
        }

        double width = MarkLayer.ActualWidth;
        double from = (markIn ?? TimeSpan.Zero).TotalSeconds / length;
        double to = (markOut ?? Player.Length).TotalSeconds / length;
        MarkBand.Visibility = Visibility.Visible;
        Canvas.SetLeft(MarkBand, Math.Clamp(from, 0, 1) * width);
        Canvas.SetTop(MarkBand, (MarkLayer.ActualHeight - MarkBand.Height) / 2);
        MarkBand.Width = Math.Max(3, (Math.Clamp(to, 0, 1) - Math.Clamp(from, 0, 1)) * width);
    }

    private void OnMarkLayerSize(object sender, SizeChangedEventArgs e) => UpdateMarks();

    private void Mark(bool start)
    {
        if (Player.Source is null)
        {
            return;
        }

        var at = Player.Now;
        if (start)
        {
            SetMarks(at, markOut is { } o && o > at ? o : null);
            ShowHud("Début du passage " + Format(at));
        }
        else
        {
            SetMarks(markIn is { } i && i < at ? i : null, at);
            ShowHud("Fin du passage " + Format(at));
        }
    }

    /// <summary>The app window, also while this player is shown in the full-screen window.</summary>
    private static MainWindow? Main => Application.Current.MainWindow as MainWindow;

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (Main is { } main)
        {
            if (IsFullscreen)
            {
                main.ToggleFullscreen(this);
            }

            main.OpenExport(this);
        }
    }

    // ---- Full screen -------------------------------------------------------------------------------

    private readonly System.Windows.Threading.DispatcherTimer idleTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private Point lastMouse;
    private bool controlsHidden;
    private bool compactBefore;

    public bool IsFullscreen { get; private set; }

    private void OnFullscreenClick(object sender, RoutedEventArgs e) => Main?.ToggleFullscreen(this);

    private bool swallowStageUp;

    private void OnStageDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            // The first click already toggled play: undo it, and skip the second click's release.
            TogglePlay();
            swallowStageUp = true;
            Main?.ToggleFullscreen(this);
            e.Handled = true;
        }
    }

    /// <summary>Shows a short message on the picture (the main window's toasts are hidden in full screen).</summary>
    public void Flash(string text) => ShowHud(text);

    /// <summary>In full screen, shows the controls again and restarts the idle countdown.</summary>
    public void WakeControls()
    {
        if (!IsFullscreen)
        {
            return;
        }

        ShowControls();
        idleTimer.Stop();
        idleTimer.Start();
    }

    /// <summary>Called by the full-screen window: square picture, floating controls that hide when idle.</summary>
    public void SetFullscreen(bool on)
    {
        if (IsFullscreen == on)
        {
            return;
        }

        IsFullscreen = on;
        // The explorer's narrow player gets its full transport while it fills the screen.
        if (on)
        {
            compactBefore = Compact;
            Compact = false;
        }
        else
        {
            Compact = compactBefore;
        }

        Stage.CornerRadius = StageShadow.CornerRadius = new CornerRadius(on ? 0 : 18);
        StageShadow.Effect = on ? null : (System.Windows.Media.Effects.Effect)FindResource("SoftShadow");
        Grid.SetRow(Controls, on ? 0 : 1);
        Controls.VerticalAlignment = on ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        // Above the camera's burned-in strip (date, time, temperature) at the bottom of the picture.
        Controls.Margin = on ? new Thickness(48, 0, 48, 84) : new Thickness(0);
        Controls.MaxWidth = on ? 1180 : double.PositiveInfinity;
        Hud.Margin = new Thickness(0, 0, 0, on ? 200 : 26);
        FullscreenButton.Content = on ? "" : "";
        FullscreenButton.ToolTip = on ? "Quitter le plein écran (Échap, F ou double-clic)" : "Plein écran (F, F11 ou double-clic sur la vidéo)";
        if (on)
        {
            MouseMove += OnFullscreenMouseMove;
            idleTimer.Tick += OnIdle;
            idleTimer.Start();
        }
        else
        {
            MouseMove -= OnFullscreenMouseMove;
            idleTimer.Tick -= OnIdle;
            idleTimer.Stop();
            ShowControls();
        }
    }

    private void OnFullscreenMouseMove(object sender, MouseEventArgs e)
    {
        // Hiding the cursor can raise a move without any motion: only real motion wakes the controls.
        var at = e.GetPosition(this);
        if ((at - lastMouse).Length < 2)
        {
            return;
        }

        lastMouse = at;
        ShowControls();
        idleTimer.Stop();
        idleTimer.Start();
    }

    private void OnIdle(object? sender, EventArgs e)
    {
        if (!Player.IsPlaying || seeking || Controls.IsMouseOver || controlsHidden)
        {
            return;
        }

        controlsHidden = true;
        Controls.IsHitTestVisible = false;
        Controls.BeginAnimation(OpacityProperty, Anim.To(0, 420, Anim.Out));
        // The stage sets its own hand cursor, which would win over the control's.
        Cursor = Cursors.None;
        Stage.Cursor = Cursors.None;
    }

    private void ShowControls()
    {
        if (!controlsHidden)
        {
            return;
        }

        controlsHidden = false;
        Controls.IsHitTestVisible = true;
        Controls.BeginAnimation(OpacityProperty, Anim.To(1, 180, Anim.Out));
        Cursor = null;
        Stage.Cursor = Cursors.Hand;
    }

    public void Open(string path)
    {
        SetMarks(null, null);
        if (!KeepAdjust && !Player.Adjust.IsNeutral)
        {
            SetAdjust(ImageAdjust.Neutral, hud: false);
        }

        Player.Open(path);
        SelectSpeed(Player.Rate, animate: false);
        ShowLoading(true);
        // The new picture eases in.
        Picture.Opacity = 0.0;
    }

    public void Close()
    {
        // The video went away (moved, renamed, list reloaded): full screen would show nothing.
        if (IsFullscreen)
        {
            Main?.ToggleFullscreen(this);
        }

        Player.Close();
        Picture.Source = null;
        ShowLoading(false);
    }

    /// <summary>A frozen copy of the picture on screen, or null.</summary>
    public System.Windows.Media.Imaging.BitmapSource? Snapshot() => Player.Snapshot();

    /// <summary>Keys shared by every page that shows a video. Returns true when handled.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.P:
                TogglePlay();
                return true;
            case Key.Left:
            case Key.Right:
                int dir = e.Key == Key.Right ? 1 : -1;
                if (shift)
                {
                    Player.Step(dir);
                }
                else
                {
                    Player.SeekBy(TimeSpan.FromSeconds(5 * dir));
                    ShowHud(dir > 0 ? "+5 s" : "−5 s");
                }

                return true;
            case Key.OemComma:
                Player.Step(-1);
                return true;
            case Key.OemPeriod:
                Player.Step(1);
                return true;
            case Key.Add:
            case Key.OemPlus:
                ChangeSpeed(1);
                return true;
            case Key.Subtract:
            case Key.OemMinus:
                ChangeSpeed(-1);
                return true;
            case Key.M:
                MuteToggle.IsChecked = Player.Muted;
                OnMute(this, new RoutedEventArgs());
                return true;
            case Key.B:
                Nudge(shift ? -10 : 10, 0, 0);
                return true;
            case Key.C:
                Nudge(0, shift ? -10 : 10, 0);
                return true;
            case Key.G:
                Nudge(0, 0, shift ? -10 : 10);
                return true;
            case Key.R:
                SetAdjust(ImageAdjust.Neutral, hud: true);
                return true;
            case Key.X:
                NextPreset();
                return true;
            case Key.I:
                Mark(start: true);
                return true;
            case Key.O:
                Mark(start: false);
                return true;
            case Key.F when !shift && !IsFullscreen:
                Main?.ToggleFullscreen(this);
                return true;
            case Key.Escape when markIn is not null || markOut is not null:
                SetMarks(null, null);
                ShowHud("Passage effacé");
                return true;
            default:
                return false;
        }
    }

    public void TogglePlay()
    {
        if (Player.Source is null)
        {
            return;
        }

        bool willPlay = !Player.IsPlaying;
        Player.TogglePlay();
        FlashIcon.Text = willPlay ? "" : "";
        var s = (ScaleTransform)FlashBadge.RenderTransform;
        s.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.To(1.25, 520, Anim.Out, 0.85));
        s.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.To(1.25, 520, Anim.Out, 0.85));
        FlashBadge.BeginAnimation(OpacityProperty, Anim.To(0, 560, Anim.Out, 1));
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(VlcPlayer.Frame):
                Picture.Source = Player.Frame;
                break;
            case nameof(VlcPlayer.IsPlaying):
                PlayIcon.Text = Player.IsPlaying ? "" : "";
                if (IsFullscreen && !Player.IsPlaying)
                {
                    // Paused or finished: the controls come back and stay.
                    ShowControls();
                }

                break;
            case nameof(VlcPlayer.Position):
                UpdateTime();
                break;
            case nameof(VlcPlayer.Length):
                UpdateTime();
                UpdateMarks();
                break;
        }
    }

    private void OnFailed(string? path)
    {
        ShowLoading(false);
        if (IsFullscreen)
        {
            Main?.ToggleFullscreen(this);
        }

        if (Main is { } main)
        {
            main.ShowToast($"Impossible de lire « {System.IO.Path.GetFileName(path)} ».", ToastKind.Error);
        }
    }

    private void OnFirstFrame()
    {
        ShowLoading(false);
        Picture.Source = Player.Frame;
        var s = (ScaleTransform)Picture.RenderTransform;
        s.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.To(1, 380, Anim.OutStrong, 1.025));
        s.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.To(1, 380, Anim.OutStrong, 1.025));
        Picture.BeginAnimation(OpacityProperty, Anim.To(1, 260, Anim.Out, 0));
    }

    private void UpdateTime()
    {
        var length = Player.Length;
        TimeText.Text = $"{Format(Player.Position)} / {Format(length)}";
        if (!seeking && length > TimeSpan.Zero)
        {
            Seek.Maximum = length.TotalSeconds;
            Seek.Value = Math.Min(Player.Position.TotalSeconds, Seek.Maximum);
        }
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private void ShowLoading(bool show)
    {
        if (show)
        {
            Spin.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
            // Only shown when loading takes a moment: no flicker on fast opens.
            var fadeIn = Anim.To(1, 250, Anim.Out, 0);
            fadeIn.BeginTime = TimeSpan.FromMilliseconds(250);
            Loading.BeginAnimation(OpacityProperty, fadeIn);
        }
        else
        {
            Loading.BeginAnimation(OpacityProperty, Anim.To(0, 150));
            Spin.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }

    // ---- Transport ---------------------------------------------------------------------------------

    private void OnStageClick(object sender, MouseButtonEventArgs e)
    {
        if (swallowStageUp)
        {
            swallowStageUp = false;
            return;
        }

        TogglePlay();
    }

    private void OnPlay(object sender, RoutedEventArgs e) => TogglePlay();

    private void OnStepBack(object sender, RoutedEventArgs e) => Player.Step(-1);

    private void OnStepForward(object sender, RoutedEventArgs e) => Player.Step(1);

    private void OnSeekDown(object sender, MouseButtonEventArgs e) => seeking = true;

    private void OnSeekUp(object sender, MouseButtonEventArgs e)
    {
        Player.Seek(TimeSpan.FromSeconds(Seek.Value));
        seeking = false;
    }

    private void OnSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (seeking)
        {
            Player.Seek(TimeSpan.FromSeconds(e.NewValue));
            TimeText.Text = $"{Format(TimeSpan.FromSeconds(e.NewValue))} / {Format(Player.Length)}";
        }
    }

    private void OnSpeed(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } chip)
        {
            double rate = double.Parse(tag, CultureInfo.InvariantCulture);
            if (Math.Abs(Player.Rate - rate) > 0.001)
            {
                Player.Rate = rate;
                AppServices.Current.Update(s => s with { PlaybackRate = rate });
            }

            Anim.MovePill(SpeedPill, chip, SpeedHost, SpeedPill.Opacity > 0);
            UpdateRateChip();
        }
    }

    private void SelectSpeed(double rate, bool animate)
    {
        var chip = rate switch { <= 0.5 => Speed05, <= 1 => Speed1, <= 2 => Speed2, _ => Speed4 };
        chip.IsChecked = true;
        Anim.MovePill(SpeedPill, chip, SpeedHost, animate);
        UpdateRateChip();
    }

    private void ChangeSpeed(int delta)
    {
        int i = Array.FindIndex(Speeds, s => s >= Player.Rate - 0.001);
        i = Math.Clamp((i < 0 ? Speeds.Length - 1 : i) + delta, 0, Speeds.Length - 1);
        SelectSpeed(Speeds[i], animate: true);
        ShowHud($"Vitesse {Speeds[i].ToString("0.#", CultureInfo.GetCultureInfo("fr-FR"))}×");
    }

    private void UpdateRateChip()
    {
        bool show = Math.Abs(Player.Rate - 1) > 0.001;
        RateChip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RateChipText.Text = Player.Rate.ToString("0.#", CultureInfo.GetCultureInfo("fr-FR")) + "×";
    }

    private void OnMute(object sender, RoutedEventArgs e)
    {
        Player.Muted = MuteToggle.IsChecked != true;
        MuteToggle.Content = Player.Muted ? "" : "";
        AppServices.Current.Update(s => s with { Muted = Player.Muted });
        if (sender == this)
        {
            ShowHud(Player.Muted ? "Son coupé" : "Son activé");
        }
    }

    // ---- Picture settings --------------------------------------------------------------------------

    private void OnAdjustToggle(object sender, RoutedEventArgs e) => Anim.Collapse(AdjustStrip, AdjustToggle.IsChecked == true);

    private static double GammaFromSlider(double v) => Math.Pow(2, v / 50);

    private static double SliderFromGamma(double g) => Math.Log2(g) * 50;

    private void OnAdjustSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (syncingSliders || !IsInitialized)
        {
            return;
        }

        var adjust = new ImageAdjust(Math.Round(BrightnessSlider.Value), Math.Round(ContrastSlider.Value),
            Math.Round(GammaFromSlider(GammaSlider.Value), 2));
        ApplyAdjust(adjust);
    }

    private void OnSliderReset(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider s)
        {
            s.Value = 0;
        }
    }

    private void OnResetAdjust(object sender, RoutedEventArgs e) => SetAdjust(ImageAdjust.Neutral, hud: false);

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: AdjustPreset p })
        {
            SetAdjust(p.Adjust, hud: true, label: p.Name);
        }
    }

    private void NextPreset()
    {
        var presets = AppServices.Current.Settings.Presets;
        if (presets.Count == 0)
        {
            return;
        }

        int i = presets.FindIndex(p => p.Adjust == Player.Adjust);
        if (i == presets.Count - 1)
        {
            SetAdjust(ImageAdjust.Neutral, hud: true);
            return;
        }

        var next = presets[i + 1];
        SetAdjust(next.Adjust, hud: true, label: next.Name);
    }

    private void Nudge(double brightness, double contrast, double gammaSteps)
    {
        var a = Player.Adjust;
        double g = GammaFromSlider(SliderFromGamma(a.Gamma) + gammaSteps);
        SetAdjust(new ImageAdjust(a.Brightness + brightness, a.Contrast + contrast, Math.Round(g, 2)).Clamped(), hud: true);
    }

    public void SetAdjust(ImageAdjust adjust, bool hud, string? label = null)
    {
        syncingSliders = true;
        BrightnessSlider.Value = adjust.Brightness;
        ContrastSlider.Value = adjust.Contrast;
        GammaSlider.Value = SliderFromGamma(adjust.Gamma);
        syncingSliders = false;
        ApplyAdjust(adjust);
        if (hud)
        {
            ShowHud(label is not null ? $"Image : {label}" : adjust.IsNeutral ? "Image d'origine" : Describe(adjust));
        }
    }

    private void ApplyAdjust(ImageAdjust adjust)
    {
        Player.Adjust = adjust;
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        BrightnessValue.Text = Signed(adjust.Brightness);
        ContrastValue.Text = Signed(adjust.Contrast);
        GammaValue.Text = adjust.Gamma.ToString("0.0", fr);
        AdjustChip.Visibility = adjust.IsNeutral ? Visibility.Collapsed : Visibility.Visible;
        AdjustChipText.Text = Describe(adjust);
        AdjustToggle.Foreground = adjust.IsNeutral ? (Brush)FindResource("Text") : (Brush)FindResource("Amber");
    }

    private static string Signed(double v) => v > 0 ? $"+{v:0}" : v < 0 ? $"−{-v:0}" : "0";

    private static string Describe(ImageAdjust a)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var parts = new List<string>();
        if (a.Brightness != 0)
        {
            parts.Add($"lum. {Signed(a.Brightness)}");
        }

        if (a.Contrast != 0)
        {
            parts.Add($"contr. {Signed(a.Contrast)}");
        }

        if (Math.Abs(a.Gamma - 1) > 0.001)
        {
            parts.Add($"ombres {a.Gamma.ToString("0.0", fr)}");
        }

        return string.Join(" · ", parts);
    }

    private void ShowHud(string text)
    {
        HudText.Text = text;
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1300) };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120)), Anim.Out));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300)), Anim.Out));
        Hud.BeginAnimation(OpacityProperty, a);
    }
}

