using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Guettor.App.Infrastructure;
using Guettor.Core.Import;
using Guettor.Core.Library;
using Guettor.Core.Naming;

namespace Guettor.App.Pages;

/// <summary>One line of the import plan.</summary>
public sealed class PlanRow(ImportItem item)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public ImportItem Item { get; } = item;
    public ImportState State => Item.State;
    public bool IsReliable => Item.Shot.IsReliable;
    public string SourceName => Item.SourceName;
    public string TargetName => Item.TargetName;
    public string DateText => VideoItem.Capitalize(Item.Shot.Value.ToString("ddd d MMM yyyy", Fr).Replace(".", ""));
    public string TimeText => Item.Shot.Value.ToString("HH:mm:ss", Fr);
    public string DurationText => Item.Duration is { } d ? d.ToString(@"m\:ss", Fr) : "";
    public string SizeText => Sizes.Format(Item.Size);
}

public static class Sizes
{
    public static string Format(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.GetCultureInfo("fr-FR")) + " Go"
        : $"{bytes / (1 << 20)} Mo";
}

/// <summary>Copies the camera card into the inbox, each file named after the time it was filmed.</summary>
public partial class ImportPage : UserControl, IPage
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private readonly MainWindow window;
    private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private string? customSource;
    private string? scannedSource;
    private string scanSignature = "";
    private IReadOnlyList<ImportItem> basePlan = [];
    private TimeSpan offset;
    private bool clockEditing;
    private bool running;
    private bool scanning;
    private CancellationTokenSource? cancel;

    public ImportPage(MainWindow window)
    {
        this.window = window;
        InitializeComponent();
        poll.Tick += async (_, _) => await ScanAsync(force: false);
    }

    private string Source => customSource ?? AppServices.Current.Settings.CardFolder;

    public void OnShown()
    {
        poll.Start();
        _ = ScanAsync(force: true);
        Focus();
    }

    public void OnHidden() => poll.Stop();

    public bool HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ImportButton.IsEnabled && PlanPanel.Visibility == Visibility.Visible)
        {
            OnImport(this, new RoutedEventArgs());
            return true;
        }

        if (e.Key == Key.Escape && running)
        {
            OnCancel(this, new RoutedEventArgs());
            return true;
        }

        return false;
    }

    // ---- Scanning ------------------------------------------------------------------------------------

    /// <summary>Lists the source when it appears or changes (cheap check first: names and sizes).</summary>
    private async Task ScanAsync(bool force)
    {
        if (running || scanning || DonePanel.Visibility == Visibility.Visible)
        {
            return;
        }

        scanning = true;
        try
        {
            await ScanCoreAsync(force);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The card was pulled out (or a file moved) while it was being read: look again next tick.
            scanSignature = "";
            basePlan = [];
            ShowSource(present: false);
        }
        finally
        {
            scanning = false;
        }
    }

    private async Task ScanCoreAsync(bool force)
    {
        string source = Source;
        string signature = await Task.Run(() => Signature(source));
        if (!force && signature == scanSignature && source == scannedSource)
        {
            return;
        }

        scanSignature = signature;
        scannedSource = source;
        if (signature.Length == 0)
        {
            basePlan = [];
            ShowSource(present: Directory.Exists(source));
            return;
        }

        SourceDetail.Text = "Lecture de la carte…";
        var library = AppServices.Current.Library;
        basePlan = await Task.Run(() =>
        {
            var index = LibraryIndex.Build(library);
            return ImportPlanner.Plan(source, index, TimeSpan.Zero);
        });
        if (Source != source)
        {
            return;
        }

        ShowSource(present: true);
    }

    private static string Signature(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return "";
            }

            var files = new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => Core.Library.VideoLibrary.IsVideo(f.FullName))
                .Select(f => $"{f.Name}:{f.Length}")
                .Order(StringComparer.Ordinal);
            return string.Join("|", files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private void ShowSource(bool present)
    {
        var plan = Planned();
        int news = plan.Count(i => i.State == ImportState.New);
        int known = plan.Count(i => i.State == ImportState.AlreadyImported);
        int busy = plan.Count(i => i.State == ImportState.Busy);
        long bytes = plan.Where(i => i.State == ImportState.New).Sum(i => i.Size);
        bool isCard = customSource is null;

        if (!present || plan.Count == 0)
        {
            SourceTitle.Text = isCard ? "Carte non détectée" : "Aucune vidéo dans ce dossier";
            SourceDetail.Text = isCard
                ? $"Guettor surveille {Source}. Insérez la carte de la caméra."
                : Source;
            if (present && isCard)
            {
                SourceTitle.Text = "La carte est vide";
                SourceDetail.Text = $"Aucune vidéo dans {Source}.";
            }

            Stats.Visibility = Visibility.Collapsed;
            ClockPanel.Visibility = Visibility.Collapsed;
            PlanPanel.Visibility = Visibility.Collapsed;
            PlanEmpty.Visibility = Visibility.Visible;
            ImportButton.IsEnabled = false;
            ImportButtonText.Text = "Importer";
            SetCardLit(false);
            return;
        }

        SourceTitle.Text = isCard ? "Carte détectée" : Path.GetFileName(Source.TrimEnd('\\')) is { Length: > 0 } n ? n : Source;
        SourceDetail.Text = Source;
        Stats.Visibility = Visibility.Visible;
        NewCount.Text = news == 0 ? "Rien de nouveau" : $"{news} nouvelle{(news > 1 ? "s" : "")} · {Sizes.Format(bytes)}";
        KnownChip.Visibility = known > 0 ? Visibility.Visible : Visibility.Collapsed;
        KnownCount.Text = $"{known} déjà importée{(known > 1 ? "s" : "")}";
        if (busy > 0)
        {
            KnownCount.Text += $" · {busy} en cours d'écriture";
            KnownChip.Visibility = Visibility.Visible;
        }

        var dated = plan.Where(i => i.State == ImportState.New).Select(i => i.Shot.Value).ToList();
        PeriodChip.Visibility = dated.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (dated.Count > 0)
        {
            DateTime first = dated.Min(), last = dated.Max();
            PeriodText.Text = first.Date == last.Date
                ? first.ToString("d MMMM yyyy", Fr)
                : $"du {first.ToString("d MMM yyyy", Fr).Replace(".", "")} au {last.ToString("d MMM yyyy", Fr).Replace(".", "")}";
        }

        ImportButton.IsEnabled = news > 0;
        ImportButtonText.Text = news > 0 ? $"Importer {news} vidéo{(news > 1 ? "s" : "")}" : "Importer";
        UpdateClockPanel();
        ShowPlan(plan);
        PlanPanel.Visibility = Visibility.Visible;
        PlanEmpty.Visibility = Visibility.Collapsed;
        SetCardLit(true);
    }

    private void ShowPlan(IReadOnlyList<ImportItem> plan)
    {
        bool all = ShowKnown.IsChecked == true;
        PlanList.ItemsSource = plan.Where(i => all || i.State != ImportState.AlreadyImported).Select(i => new PlanRow(i)).ToList();
    }

    private void OnShowKnown(object sender, RoutedEventArgs e) => ShowPlan(Planned());

    /// <summary>The plan with the clock correction applied (names follow the corrected time).</summary>
    private IReadOnlyList<ImportItem> Planned()
    {
        if (offset == TimeSpan.Zero)
        {
            return basePlan;
        }

        return basePlan.Select(i =>
        {
            var shot = i.Shot.Shift(offset);
            string target = VideoName.HasDate(i.SourceName) ? i.SourceName : VideoName.WithDate(i.SourceName, shot.Value);
            return i with { Shot = shot, TargetName = target };
        }).ToList();
    }

    private void SetCardLit(bool lit)
    {
        CardGlyph.Text = lit ? "" : "";
        CardGlyph.Foreground = (Brush)FindResource(lit ? "Accent" : "Faint");
        CardShape.Stroke = (Brush)FindResource(lit ? "AccentSoft" : "Line");
        if (lit)
        {
            var pulse = new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(1.8))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = Anim.InOut,
            };
            CardHalo.BeginAnimation(OpacityProperty, pulse);
        }
        else
        {
            CardHalo.BeginAnimation(OpacityProperty, Anim.To(0, 300));
        }
    }

    private void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Dossier contenant les vidéos à importer",
            InitialDirectory = Directory.Exists(Source) ? Source : "",
        };
        if (dialog.ShowDialog(window) == true)
        {
            customSource = string.Equals(dialog.FolderName, AppServices.Current.Settings.CardFolder, StringComparison.OrdinalIgnoreCase)
                ? null
                : dialog.FolderName;
            offset = TimeSpan.Zero;
            clockEditing = false;
            _ = ScanAsync(force: true);
        }
    }

    // ---- Camera clock --------------------------------------------------------------------------------

    private void UpdateClockPanel()
    {
        var news = basePlan.Where(i => i.State == ImportState.New && i.Shot.IsReliable).ToList();
        if (news.Count == 0)
        {
            ClockPanel.Visibility = Visibility.Collapsed;
            return;
        }

        DateTime newest = news.Max(i => i.Shot.Value);
        bool tooOld = newest < DateTime.Now.AddDays(-200);
        bool future = newest > DateTime.Now.AddDays(1);
        bool show = tooOld || future || clockEditing || offset != TimeSpan.Zero;
        ClockPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            return;
        }

        ClockTitle.Text = offset != TimeSpan.Zero ? "Dates corrigées" : "L'horloge de la caméra semble fausse";
        ClockDetail.Text = tooOld
            ? $"La dernière vidéo est datée du {newest.ToString("d MMMM yyyy", Fr)} : la caméra a sans doute perdu l'heure (piles changées ?). Vous pouvez décaler toutes les dates."
            : future
                ? $"La dernière vidéo est datée du {newest.ToString("d MMMM yyyy", Fr)}, dans le futur. Vous pouvez décaler toutes les dates."
                : "Toutes les dates de cette carte seront décalées du même écart.";
        ClockEditor.Visibility = clockEditing ? Visibility.Visible : Visibility.Collapsed;
        ClockFixButton.Visibility = clockEditing ? Visibility.Collapsed : Visibility.Visible;
        ClockResetButton.Visibility = clockEditing || offset != TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
        ClockResetButton.Content = offset != TimeSpan.Zero ? "Annuler la correction" : "Ne pas corriger";
    }

    private ImportItem? FirstNew() =>
        basePlan.Where(i => i.State == ImportState.New).OrderBy(i => i.Shot.Value).FirstOrDefault();

    private void OnClockFix(object sender, RoutedEventArgs e)
    {
        clockEditing = true;
        if (FirstNew() is { } first)
        {
            var shown = first.Shot.Value + offset;
            RealDate.Text = shown.ToString("dd/MM/yyyy", Fr);
            RealTime.Text = shown.ToString("HH:mm", Fr);
        }

        UpdateClockPanel();
        Anim.Enter(ClockEditor, 6, 260);
    }

    private void OnClockReset(object sender, RoutedEventArgs e)
    {
        clockEditing = false;
        offset = TimeSpan.Zero;
        OffsetText.Text = "";
        ShowSource(present: true);
    }

    private void OnClockTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!clockEditing || FirstNew() is not { } first)
        {
            return;
        }

        if (!DateTime.TryParseExact(RealDate.Text.Trim(), ["d/M/yyyy", "dd/MM/yyyy"], Fr, DateTimeStyles.None, out var date))
        {
            OffsetText.Text = "date attendue, par ex. 12/12/2026";
            return;
        }

        if (!TimeSpan.TryParseExact(RealTime.Text.Trim().Replace('h', ':'), [@"h\:mm", @"hh\:mm"], Fr, out var time) || time >= TimeSpan.FromDays(1))
        {
            OffsetText.Text = "heure attendue, par ex. 21:45";
            return;
        }

        var real = date.Date + time;
        // Keep the camera's seconds: the user types minutes.
        var camera = first.Shot.Value;
        offset = real - new DateTime(camera.Year, camera.Month, camera.Day, camera.Hour, camera.Minute, 0);
        OffsetText.Text = offset == TimeSpan.Zero ? "aucun décalage" : "décalage de " + Describe(offset);
        ShowSource(present: true);
    }


    private static string Describe(TimeSpan span)
    {
        string sign = span < TimeSpan.Zero ? "−" : "+";
        span = span.Duration();
        var parts = new List<string>();
        if (span.Days > 0)
        {
            parts.Add($"{span.Days} j");
        }

        if (span.Hours > 0)
        {
            parts.Add($"{span.Hours} h");
        }

        if (span.Minutes > 0)
        {
            parts.Add($"{span.Minutes} min");
        }

        return sign + string.Join(" ", parts);
    }

    // ---- Import ----------------------------------------------------------------------------------------

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var plan = Planned();
        var todo = plan.Where(i => i.State == ImportState.New).ToList();
        if (todo.Count == 0 || running)
        {
            return;
        }

        var library = AppServices.Current.Library;
        running = true;
        importedSource = scannedSource;
        cancel = new CancellationTokenSource();
        ShowPanel(ProgressPanel);
        ProgressTitle.Text = $"Copie de {todo.Count} vidéo{(todo.Count > 1 ? "s" : "")}…";
        SetProgress(0, animate: false);
        StartSheen();
        var importer = new Importer(AppServices.Current.Journal);
        var clock = Stopwatch.StartNew();
        var progress = new Progress<ImportProgress>(p => OnProgress(p, clock.Elapsed));
        ImportResult? result = null;
        bool cancelled = false;
        try
        {
            result = await importer.RunAsync(todo, library.InboxPath, progress, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            window.ShowToast("La copie a échoué : " + ex.Message, ToastKind.Error);
        }
        finally
        {
            running = false;
            cancel.Dispose();
            cancel = null;
            StopSheen();
        }

        ShowDone(result, cancelled);
    }

    private void OnProgress(ImportProgress p, TimeSpan elapsed)
    {
        double ratio = p.BytesTotal == 0 ? 0 : (double)p.BytesDone / p.BytesTotal;
        SetProgress(ratio, animate: true);
        ProgressPercent.Text = $"{ratio * 100:0} %";
        ProgressDetail.Text = $"{Math.Min(p.Done + 1, p.Total)} sur {p.Total} · {Sizes.Format(p.BytesDone)} sur {Sizes.Format(p.BytesTotal)}";
        double seconds = elapsed.TotalSeconds;
        if (seconds > 1.5 && p.BytesDone > 0)
        {
            double speed = p.BytesDone / seconds;
            var left = TimeSpan.FromSeconds((p.BytesTotal - p.BytesDone) / speed);
            ProgressSpeed.Text = $"{speed / (1 << 20):0} Mo/s · encore {(left.TotalMinutes >= 1 ? $"{(int)left.TotalMinutes} min {left.Seconds:00} s" : $"{left.Seconds} s")}";
        }

        ProgressFile.Text = p.Current ?? "";
    }

    private void SetProgress(double ratio, bool animate)
    {
        var track = (FrameworkElement)ProgressFill.Parent;
        double width = Math.Max(0, track.ActualWidth * ratio);
        if (animate)
        {
            ProgressFill.BeginAnimation(WidthProperty, Anim.To(width, 250));
        }
        else
        {
            ProgressFill.BeginAnimation(WidthProperty, null);
            ProgressFill.Width = width;
        }
    }

    private void StartSheen()
    {
        var track = (FrameworkElement)ProgressFill.Parent;
        ProgressSheen.Opacity = 1;
        SheenMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-140, Math.Max(400, track.ActualWidth), TimeSpan.FromSeconds(1.6))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = Anim.InOut,
        });

    }

    private void StopSheen()
    {
        SheenMove.BeginAnimation(TranslateTransform.XProperty, null);
        ProgressSheen.Opacity = 0;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        cancel?.Cancel();
        CancelButton.IsEnabled = false;
        ProgressTitle.Text = "Arrêt de la copie…";
    }

    private void ShowDone(ImportResult? result, bool cancelled)
    {
        CancelButton.IsEnabled = true;
        int ok = result?.Imported.Count ?? 0;
        int failed = result?.Failed.Count ?? 0;
        if (result is null && !cancelled)
        {
            ShowPanel(PlanPanel);
            _ = ScanAsync(force: true);
            return;
        }

        ShowPanel(DonePanel);
        ImportButton.IsEnabled = false;
        ClockPanel.Visibility = Visibility.Collapsed;
        if (cancelled)
        {
            DoneTitle.Text = "Copie arrêtée";
            DoneDetail.Text = "Les vidéos déjà copiées sont dans « A trier ». Relancez l'import pour copier les autres : celles qui sont déjà là ne seront pas recopiées.";
        }
        else
        {
            DoneTitle.Text = ok == 0 ? "Aucune vidéo copiée"
                : $"{ok} vidéo{(ok > 1 ? "s" : "")} prête{(ok > 1 ? "s" : "")} à trier";
            DoneDetail.Text = failed == 0
                ? (ok == 1 ? "Elle est dans « A trier », nommée avec sa date de prise de vue." : "Elles sont dans « A trier », nommées avec leur date de prise de vue.") + " La carte n'a pas été modifiée."
                : $"{failed} n'ont pas pu être copiées ({result!.Failed[0].Error}). Les autres sont dans « A trier ».";
        }

        GoSortButton.Visibility = ok > 0 || cancelled ? Visibility.Visible : Visibility.Collapsed;
        HideErase();
        EraseCardButton.Visibility = !cancelled && failed == 0 && ok > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlayCheck();
        window.Sorter.Reload(keepCurrent: true);
        if (ok > 0)
        {
            window.ShowToast($"{ok} vidéo{(ok > 1 ? "s" : "")} importée{(ok > 1 ? "s" : "")}.");
        }

    }

    // ---- Emptying the card ------------------------------------------------------------------------------

    private IReadOnlyList<CardCopy> erasePlan = [];
    private string? importedSource;
    private CancellationTokenSource? eraseCheck;

    private async void OnEraseCard(object sender, RoutedEventArgs e)
    {
        // The folder that was imported, not whatever the settings point at now.
        if (importedSource is not { } card || eraseCheck is not null)
        {
            return;
        }

        var library = AppServices.Current.Library;
        eraseCheck = new CancellationTokenSource();
        var label = (TextBlock)((StackPanel)EraseCardButton.Content).Children[1];
        EraseCardButton.IsEnabled = false;
        var progress = new Progress<double>(p => label.Text = $"Vérification… {p * 100:0} %");
        try
        {
            var token = eraseCheck.Token;
            erasePlan = await Task.Run(() => CardCleaner.Plan(card, LibraryIndex.Build(library), progress, token));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            window.ShowToast("Carte illisible : " + ex.Message, ToastKind.Error);
            return;
        }
        finally
        {
            eraseCheck.Dispose();
            eraseCheck = null;
            label.Text = "Vider la carte";
            EraseCardButton.IsEnabled = true;
        }

        if (DonePanel.Visibility != Visibility.Visible)
        {
            erasePlan = [];
            return;
        }

        int total = VideoCountOnCard(card);
        if (erasePlan.Count == 0)
        {
            window.ShowToast("Aucune vidéo de la carte n'a de copie identique : rien à effacer.", ToastKind.Info);
            return;
        }

        int n = erasePlan.Count;
        EraseTitle.Text = n == 1 ? "Effacer 1 vidéo de la carte ?" : $"Effacer {n} vidéos de la carte ?";
        EraseDetail.Text = (n == total ? (n == 1 ? "Elle a " : "Toutes ont ") : $"{n} sur {total} ont ")
            + "une copie identique, octet par octet, dans la bibliothèque. Une carte n'a pas de corbeille : "
            + (n == 1 ? "elle sera effacée" : "elles seront effacées") + " pour de bon."
            + (n < total ? " Les autres restent sur la carte." : "");
        EraseGo.Content = n == 1 ? "Effacer la vidéo" : $"Effacer les {n} vidéos";
        EraseConfirm.Visibility = Visibility.Visible;
        Anim.Enter(EraseConfirm, 8, 260);
    }

    private static int VideoCountOnCard(string card)
    {
        try
        {
            return VideoLibrary.Videos(card).Count();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private void HideErase()
    {
        eraseCheck?.Cancel();
        erasePlan = [];
        EraseConfirm.Visibility = Visibility.Collapsed;
    }

    private void OnEraseCancel(object sender, RoutedEventArgs e) => HideErase();

    private async void OnEraseGo(object sender, RoutedEventArgs e)
    {
        var plan = erasePlan;
        HideErase();
        if (plan.Count == 0)
        {
            return;
        }

        EraseCardButton.IsEnabled = false;
        SourceCard.IsEnabled = false;
        try
        {
            var (erased, kept) = await Task.Run(() => CardCleaner.Erase(plan, AppServices.Current.Journal));
            EraseCardButton.Visibility = Visibility.Collapsed;
            if (erased > 0)
            {
                DoneDetail.Text = DoneDetail.Text.Replace("La carte n'a pas été modifiée.", "La carte a été vidée.");
            }

            if (kept.Count == 0)
            {
                window.ShowToast(erased == 1 ? "1 vidéo effacée de la carte" : $"{erased} vidéos effacées de la carte", ToastKind.Success);
            }
            else
            {
                window.ShowToast($"{erased} effacée(s), {kept.Count} gardée(s) : {kept[0].Error}", ToastKind.Error);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            window.ShowToast("Effacement interrompu : " + ex.Message, ToastKind.Error);
        }
        finally
        {
            EraseCardButton.IsEnabled = true;
            SourceCard.IsEnabled = true;
            scanSignature = "";
        }
    }
    private void PlayCheck()
    {
        var s = (ScaleTransform)DoneBadge.RenderTransform;
        s.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.To(1, 520, Anim.Back, 0.4));
        s.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.To(1, 520, Anim.Back, 0.4));
        var draw = Anim.To(0, 420, Anim.Out, 12);
        draw.BeginTime = TimeSpan.FromMilliseconds(220);
        DoneCheck.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, draw);
    }

    private void ShowPanel(FrameworkElement panel)
    {
        if (panel != DonePanel)
        {
            HideErase(); // leaving the result: a plan made for that card must not survive
        }

        foreach (var p in new FrameworkElement[] { PlanPanel, ProgressPanel, DonePanel })
        {
            p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
        }

        PlanEmpty.Visibility = Visibility.Collapsed;
        SourceCard.IsEnabled = panel != ProgressPanel;
        ClockPanel.IsEnabled = panel != ProgressPanel;
        Anim.Enter(panel, 12, 340);
    }

    private void OnGoSort(object sender, RoutedEventArgs e)
    {
        OnBackToPlan(sender, e);
        window.GoToSort();
    }

    private void OnBackToPlan(object sender, RoutedEventArgs e)
    {
        ShowPanel(PlanPanel);
        offset = TimeSpan.Zero;
        clockEditing = false;
        _ = ScanAsync(force: true);
    }
}
