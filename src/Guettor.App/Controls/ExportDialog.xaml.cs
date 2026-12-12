using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Guettor.App.Infrastructure;
using Guettor.Core.Media;
using Guettor.Core.Naming;

namespace Guettor.App.Controls;

/// <summary>What to export: the video, where the player is, the marked passage and the picture settings.</summary>
public sealed record ExportRequest(
    string Source,
    TimeSpan Position,
    TimeSpan? Length,
    TimeSpan? MarkIn,
    TimeSpan? MarkOut,
    ImageAdjust Adjust,
    ImageSource? Picture);

/// <summary>The export sheet: passage, quality, sound, picture settings, then progress and result.</summary>
public partial class ExportDialog : UserControl
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private ExportRequest? request;
    private CancellationTokenSource? cancel;
    private string? result;
    private bool running;

    public ExportDialog()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
    }

    public event Action? Closed;

    public bool IsOpen => Visibility == Visibility.Visible;

    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    public void Open(ExportRequest r)
    {
        request = r;
        result = null;
        SetupPanel.Visibility = Visibility.Visible;
        RunPanel.Visibility = Visibility.Collapsed;
        SourceText.Text = Path.GetFileName(r.Source);
        PreviewImage.Source = r.Picture;
        WholeText.Text = r.Length is { } l ? $"Toute la vidéo ({Clock(l)})" : "Toute la vidéo";
        bool marked = r.MarkIn is not null || r.MarkOut is not null;
        StartBox.Text = Clock(r.MarkIn ?? TimeSpan.Zero);
        EndBox.Text = Clock(r.MarkOut ?? r.Length ?? TimeSpan.Zero);
        (marked ? PartRadio : WholeRadio).IsChecked = true;
        AdjustCheck.Visibility = r.Adjust.IsNeutral ? Visibility.Collapsed : Visibility.Visible;
        AdjustCheck.Content = "Appliquer les réglages d'image (" + DescribeAdjust(r.Adjust) + ")";
        AdjustCheck.IsChecked = true;
        UpdateRange();
        Visibility = Visibility.Visible;
        Opacity = 0;
        Anim.Fade(this, 1, 180);
        Anim.Enter(Card, 16, 360);
        Focus();
    }

    public void Close()
    {
        if (running)
        {
            return;
        }

        Anim.Fade(this, 0, 160, () =>
        {
            Visibility = Visibility.Collapsed;
            PreviewImage.Source = null;
        });
        Closed?.Invoke();
    }

    public bool HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (running)
            {
                cancel?.Cancel();
            }
            else
            {
                Close();
            }

            return true;
        }

        if (e.Key == Key.Enter && !running && SetupPanel.Visibility == Visibility.Visible && Keyboard.FocusedElement is not TextBox)
        {
            OnExport(this, new RoutedEventArgs());
            return true;
        }

        return true; // modal: nothing else reaches the page underneath
    }

    // ---- Range ----------------------------------------------------------------------------------------

    private static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", Fr) : t.ToString(@"m\:ss", Fr);

    private static TimeSpan? ParseClock(string text)
    {
        text = text.Trim().Replace(',', '.');
        string[] formats = [@"m\:ss", @"mm\:ss", @"h\:mm\:ss", @"m\:ss\.f", @"m\:ss\.ff"];
        if (TimeSpan.TryParseExact(text, formats, CultureInfo.InvariantCulture, out var t))
        {
            return t;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s >= 0
            ? TimeSpan.FromSeconds(s)
            : null;
    }

    private void OnRangeChanged(object sender, RoutedEventArgs e) => UpdateRange();

    private void OnRangeText(object sender, TextChangedEventArgs e) => UpdateRange();

    private void OnQualityChanged(object sender, RoutedEventArgs e) => UpdateRange();

    /// <summary>The passage to export (null bounds = start / end of the video), or an error message.</summary>
    private (TimeSpan? Start, TimeSpan? End, string? Error) Range()
    {
        if (PartRadio.IsChecked != true || request is null)
        {
            return (null, null, null);
        }

        var start = ParseClock(StartBox.Text);
        var end = ParseClock(EndBox.Text);
        if (start is null || end is null)
        {
            return (null, null, "Heures attendues au format 0:05.");
        }

        if (end <= start)
        {
            return (null, null, "La fin doit être après le début.");
        }

        if (request.Length is { } l && start >= l)
        {
            return (null, null, $"La vidéo dure {Clock(l)}.");
        }

        return (start, request.Length is { } len && end >= len ? null : end, null);
    }

    private void UpdateRange()
    {
        if (request is null || !IsInitialized)
        {
            return;
        }

        RangeEditor.IsEnabled = PartRadio.IsChecked == true;
        RangeEditor.Opacity = RangeEditor.IsEnabled ? 1 : 0.4;
        var (start, end, error) = Range();
        RangeError.Text = error ?? "";
        RangeError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = error is null && AppServices.Current.Exporter is not null;
        var length = (end ?? request.Length ?? TimeSpan.Zero) - (start ?? TimeSpan.Zero);
        LengthText.Text = Clock(length < TimeSpan.Zero ? TimeSpan.Zero : length);
        TargetText.Text = TargetPath(start, end);
        TargetText.ToolTip = TargetText.Text;
        if (AppServices.Current.Exporter is null)
        {
            RangeError.Text = "ffmpeg est introuvable : choisissez-le dans les réglages.";
            RangeError.Visibility = Visibility.Visible;
        }
    }

    private static string SizeText(double bytes) => bytes >= 1 << 30
        ? (bytes / (1 << 30)).ToString("0.0", Fr) + " Go"
        : Math.Max(1, Math.Round(bytes / (1 << 20))).ToString("0", Fr) + " Mo";

    private string TargetPath(TimeSpan? start, TimeSpan? end)
    {
        var library = AppServices.Current.Library;
        string stem = Path.GetFileNameWithoutExtension(request!.Source);
        if (start is not null || end is not null)
        {
            stem += $"_{Stamp(start ?? TimeSpan.Zero)}-{Stamp(end ?? request.Length ?? TimeSpan.Zero)}";
        }

        if (CompactRadio.IsChecked == true)
        {
            stem += "_leger";
        }

        return Path.Combine(library.ExportPath, stem + ".mp4");

        static string Stamp(TimeSpan t) => $"{(int)t.TotalMinutes}m{t.Seconds:00}";
    }

    private static string DescribeAdjust(ImageAdjust a)
    {
        var parts = new List<string>();
        if (a.Brightness != 0)
        {
            parts.Add($"lum. {a.Brightness:+0;−0}");
        }

        if (a.Contrast != 0)
        {
            parts.Add($"contr. {a.Contrast:+0;−0}");
        }

        if (Math.Abs(a.Gamma - 1) > 0.001)
        {
            parts.Add("ombres " + a.Gamma.ToString("0.0", Fr));
        }

        return string.Join(" · ", parts);
    }

    // ---- Export -----------------------------------------------------------------------------------------

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (request is null || running || AppServices.Current.Exporter is not { } exporter)
        {
            return;
        }

        var (start, end, error) = Range();
        if (error is not null)
        {
            return;
        }

        var options = new ExportOptions(
            request.Source,
            TargetPath(start, end),
            start,
            end,
            CompactRadio.IsChecked == true ? ExportQuality.Compact : ExportQuality.Faithful,
            AudioCheck.IsChecked == true,
            AdjustCheck.IsChecked == true && AdjustCheck.Visibility == Visibility.Visible ? request.Adjust : null);

        running = true;
        cancel = new CancellationTokenSource();
        SetupPanel.Visibility = Visibility.Collapsed;
        RunPanel.Visibility = Visibility.Visible;
        Anim.Enter(RunPanel, 8, 260);
        RunTitle.Text = "Export en cours…";
        RunDetail.Text = Path.GetFileName(options.Output);
        RunButton.Content = "Arrêter";
        RevealButton.Visibility = Visibility.Collapsed;
        SetProgress(0);
        var clock = Stopwatch.StartNew();
        var progress = new Progress<double>(p =>
        {
            SetProgress(p);
            string left = p > 0.03 ? $" · encore {Math.Max(1, (int)(clock.Elapsed.TotalSeconds * (1 - p) / p))} s" : "";
            RunPercent.Text = $"{p * 100:0} %{left}";
        });

        try
        {
            result = await exporter.RunAsync(options, progress, cancel.Token);
            SetProgress(1);
            RunTitle.Text = "Vidéo exportée";
            RunDetail.Text = $"{Path.GetFileName(result)} · {SizeText(new FileInfo(result).Length)} · {clock.Elapsed.TotalSeconds:0} s";
            RunPercent.Text = "";
            RevealButton.Visibility = Visibility.Visible;
            RunButton.Content = "Fermer";
            Main?.ShowToast("Exportée dans « " + AppServices.Current.Library.ExportName + " »");
        }
        catch (OperationCanceledException)
        {
            RunTitle.Text = "Export arrêté";
            RunDetail.Text = "Aucun fichier n'a été laissé.";
            RunPercent.Text = "";
            RunButton.Content = "Fermer";
        }
        catch (Exception ex) when (ex is FfmpegException or IOException or UnauthorizedAccessException)
        {
            RunTitle.Text = "L'export a échoué";
            RunDetail.Text = ex.Message;
            RunPercent.Text = "";
            RunButton.Content = "Fermer";
        }
        finally
        {
            running = false;
            cancel.Dispose();
            cancel = null;
        }
    }

    private void SetProgress(double ratio)
    {
        double width = Math.Max(0, RunTrack.ActualWidth * Math.Clamp(ratio, 0, 1));
        RunFill.BeginAnimation(WidthProperty, Anim.To(width, 220));
    }

    private void OnRunButton(object sender, RoutedEventArgs e)
    {
        if (running)
        {
            cancel?.Cancel();
            RunTitle.Text = "Arrêt…";
        }
        else
        {
            Close();
        }
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        if (result is not null && File.Exists(result))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result}\"") { UseShellExecute = true });
        }
    }

    // ---- Still picture ----------------------------------------------------------------------------------

    private async void OnCapture(object sender, RoutedEventArgs e)
    {
        if (request is not null && Main is { } main)
        {
            await Capture(main, request, AdjustCheck.IsChecked == true);
        }
    }

    /// <summary>Saves the picture at the player's position as a JPEG in the export folder.</summary>
    public static async Task Capture(MainWindow main, ExportRequest r, bool applyAdjust = true)
    {
        if (AppServices.Current.Ffmpeg is not { } ffmpeg)
        {
            main.ShowToast("ffmpeg est introuvable : choisissez-le dans les réglages.", ToastKind.Error);
            return;
        }

        var library = AppServices.Current.Library;
        var at = r.Position;
        string name = $"{Path.GetFileNameWithoutExtension(r.Source)}_{(int)at.TotalMinutes}m{at.Seconds:00}s{at.Milliseconds / 100}.jpg";
        string target = VideoName.FreePath(Path.Combine(library.ExportPath, name));
        string part = VideoName.FreePath(target + ".part.jpg");
        try
        {
            Directory.CreateDirectory(library.ExportPath);
            await ffmpeg.RunAsync(FfmpegArgs.Frame(r.Source, at, part, adjust: applyAdjust ? r.Adjust : null, quality: 2));
            target = VideoName.FreePath(target);
            File.Move(part, target);
            AppServices.Current.Journal.Write("capture", r.Source, target);
            main.ShowToast($"Image enregistrée : {Path.GetFileName(target)}", ToastKind.Success, "Afficher",
                () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true }));
        }
        catch (Exception ex) when (ex is FfmpegException or IOException or UnauthorizedAccessException)
        {
            main.ShowToast("Capture impossible : " + ex.Message, ToastKind.Error);
        }
        finally
        {
            try
            {
                if (File.Exists(part))
                {
                    File.Delete(part);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private void OnBackdrop(object sender, MouseButtonEventArgs e)
    {
        if (!running)
        {
            Close();
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
