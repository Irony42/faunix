using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Faunix.App.Controls;
using Faunix.App.Infrastructure;
using Faunix.Core.Library;
using Faunix.Core.Naming;
using Faunix.Core.Sorting;

namespace Faunix.App.Pages;

public enum FolderKind
{
    All,
    Inbox,
    Category,
    Root,
    Export,
}

/// <summary>An entry of the explorer's folder list.</summary>
public sealed partial class FolderEntry : ObservableObject
{
    public FolderEntry(string name, string? path, FolderKind kind, string glyph, bool separatorAbove = false)
    {
        Name = name;
        Path = path;
        Kind = kind;
        Glyph = glyph;
        IsSeparatorAbove = separatorAbove;
    }

    public string Name { get; }
    public string? Path { get; }
    public FolderKind Kind { get; }
    public string Glyph { get; }
    public bool IsSeparatorAbove { get; }

    [ObservableProperty]
    public partial int Count { get; set; }
}

/// <summary>A proposed rename in the repair dialog.</summary>
public sealed partial class RepairRow : ObservableObject
{
    public RepairRow(RepairItem item)
    {
        Item = item;
        IsChecked = true;
    }

    public RepairItem Item { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    public string OldName => Item.OldName;
    public string NewName => Item.NewName;
    public string Folder => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Item.Path)) ?? "";

    public string ReasonText => Item.Reason == RepairReason.PreviousDay ? "décalée d'un jour" : "sans date";
}

/// <summary>Every video of the library as a thumbnail grid, by month, with a preview and bulk moves.</summary>
public partial class ExplorerPage : UserControl, IPage, IVideoPage, INotifyPropertyChanged
{
    private readonly MainWindow window;
    private readonly ObservableCollection<FolderEntry> folders = [];
    private ObservableCollection<VideoItem> items = [];
    private ListCollectionView view = null!;
    private List<RepairRow> repairs = [];
    private int periodDays;
    private string search = "";
    private bool loading;
    private bool reloadRequested;
    private bool suspendSelection;
    private int thumbnailRun;
    private int repairRun;
    private bool loadedOnce;
    private VideoItem? previewed;

    public ExplorerPage(MainWindow window)
    {
        this.window = window;
        InitializeComponent();
        DataContext = this;
        Player.Compact = true;
        Folders.ItemsSource = folders;
        SetItems([]);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public double CardWidth => 212;

    public double CardHeight => 119;

    public Visibility FolderTagVisibility =>
        Folders.SelectedItem is FolderEntry { Kind: FolderKind.All } ? Visibility.Visible : Visibility.Collapsed;

    private Sorter Sorter => AppServices.Current.Sorter;

    public PlayerView? ActivePlayer => previewed is not null ? Player : null;

    public void OnShown()
    {
        _ = LoadAsync();
        Focus();
    }

    public void OnHidden()
    {
        Player.Player.Pause();
    }

    // ---- Loading ---------------------------------------------------------------------------------------

    private async Task LoadAsync()
    {
        if (loading)
        {
            // A load is running: it will start over once done, so this change is not lost.
            reloadRequested = true;
            return;
        }

        loading = true;
        try
        {
            do
            {
                reloadRequested = false;
                try
                {
                    await LoadCoreAsync();
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    window.ShowToast("Lecture des dossiers impossible : " + e.Message, ToastKind.Error);
                    LogError(e);
                }
            }
            while (reloadRequested);
        }
        finally
        {
            loading = false;
        }
    }

    private static void LogError(Exception e)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppServices.DataFolder, "errors.log"), $"{DateTime.Now:O} {e}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }

    private async Task LoadCoreAsync()
    {
        var library = AppServices.Current.Library;
        string? selectedPath = (Folders.SelectedItem as FolderEntry)?.Path;
        var selectedKind = (Folders.SelectedItem as FolderEntry)?.Kind ?? FolderKind.All;
        var previous = items.ToDictionary(i => i.Path, StringComparer.OrdinalIgnoreCase);

        var (entries, videos) = await Task.Run(() =>
        {
            var list = new List<(FolderEntry Entry, IReadOnlyList<string> Files)>();
            if (!Directory.Exists(library.Root))
            {
                return (list, new List<VideoItem>());
            }

            list.Add((new FolderEntry(library.InboxName, library.InboxPath, FolderKind.Inbox, ""), VideoLibrary.Videos(library.InboxPath)));
            bool first = true;
            foreach (var c in library.Categories())
            {
                list.Add((new FolderEntry(c.Name, c.Path, FolderKind.Category, "", first), VideoLibrary.Videos(c.Path)));
                first = false;
            }

            var loose = VideoLibrary.Videos(library.Root);
            if (loose.Count > 0)
            {
                list.Add((new FolderEntry("Non classées", library.Root, FolderKind.Root, "", true), loose));
            }

            var exports = VideoLibrary.Videos(library.ExportPath);
            if (exports.Count > 0)
            {
                list.Add((new FolderEntry(library.ExportName, library.ExportPath, FolderKind.Export, "", loose.Count == 0), exports));
            }

            var made = new List<VideoItem>();
            foreach (var (_, files) in list)
            {
                foreach (string f in files.Where(f => !Sorter.IsPendingTrash(f)))
                {
                    made.Add(previous.TryGetValue(f, out var known) ? known : new VideoItem(f));
                }
            }

            return (list, made);
        });

        var all = new FolderEntry("Toutes les vidéos", null, FolderKind.All, "");
        all.Count = videos.Count(v => !IsExport(v, library));
        folders.Clear();
        folders.Add(all);
        foreach (var (entry, files) in entries)
        {
            entry.Count = files.Count(f => !Sorter.IsPendingTrash(f));
            folders.Add(entry);
        }

        var selectedAgain = folders.FirstOrDefault(f => f.Kind == selectedKind && string.Equals(f.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
            ?? all;
        string? previewPath = previewed?.Path;
        // Rebuilding the grid clears the selection: the preview must not stop and restart for that.
        suspendSelection = true;
        try
        {
            SetItems(videos);
            Folders.SelectedItem = selectedAgain;
            if (previewPath is not null && items.FirstOrDefault(i => i.Path.Equals(previewPath, StringComparison.OrdinalIgnoreCase)) is { } again)
            {
                Grid.SelectedItem = again;
            }
        }
        finally
        {
            suspendSelection = false;
        }

        if (previewed is not null && !items.Contains(previewed))
        {
            Preview(null);
        }

        UpdateSelectionBar();

        loadedOnce = true;
        view.Refresh();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FolderTagVisibility)));
        UpdateEmpty();
        _ = LoadThumbnailsAsync();
        _ = PlanRepairsAsync();
    }

    /// <summary>Replaces the grid's content in one go (a new view: no per-item regrouping).</summary>
    private void SetItems(IEnumerable<VideoItem> videos)
    {
        items = new ObservableCollection<VideoItem>(videos);
        view = new ListCollectionView(items) { Filter = o => o is VideoItem v && Matches(v) };
        view.SortDescriptions.Add(new SortDescription(nameof(VideoItem.Month), ListSortDirection.Descending));
        view.SortDescriptions.Add(new SortDescription("Shot.Value", ListSortDirection.Descending));
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(VideoItem.MonthText)));
        Grid.ItemsSource = view;
    }

    private static bool IsExport(VideoItem v, VideoLibrary library) =>
        string.Equals(Path.GetDirectoryName(v.Path)?.TrimEnd('\\'), library.ExportPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Thumbnails of the visible filter first, top to bottom (the cache runs four ffmpeg at once).</summary>
    private async Task LoadThumbnailsAsync()
    {
        // Each filter change starts a new run; older runs stop at their next batch.
        int run = ++thumbnailRun;
        var order = view.Cast<VideoItem>().Where(v => v.Thumbnail is null).ToList();
        try
        {
            foreach (var batch in order.Chunk(8))
            {
                if (run != thumbnailRun)
                {
                    return;
                }

                await Task.WhenAll(batch.Select(v => v.LoadThumbnailAsync()));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            LogError(e);
        }
    }

    private bool Matches(VideoItem v)
    {
        var folder = Folders.SelectedItem as FolderEntry;
        var library = AppServices.Current.Library;
        bool inFolder = folder is null || folder.Kind == FolderKind.All
            ? !IsExport(v, library)
            : string.Equals(Path.GetDirectoryName(v.Path)?.TrimEnd('\\'), folder.Path?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        if (!inFolder)
        {
            return false;
        }

        if (periodDays > 0 && v.Shot.Value < DateTime.Now.AddDays(-periodDays))
        {
            return false;
        }

        if (search.Length == 0)
        {
            return true;
        }

        return v.FileName.Contains(search, StringComparison.OrdinalIgnoreCase)
            || v.Shot.Value.ToString("yyyy-MM-dd").Contains(search, StringComparison.OrdinalIgnoreCase)
            || v.ShortDateText.Contains(search, StringComparison.OrdinalIgnoreCase)
            || v.FolderName.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private void Refilter()
    {
        view.Refresh();
        UpdateEmpty();
        _ = LoadThumbnailsAsync();
    }

    private void UpdateEmpty()
    {
        bool empty = !view.Cast<object>().Any();
        GridEmpty.Visibility = empty && loadedOnce ? Visibility.Visible : Visibility.Collapsed;
        GridEmptyText.Text = search.Length > 0 || periodDays > 0 ? "Aucune vidéo ne correspond." : "Ce dossier est vide.";
    }

    // ---- Filters -----------------------------------------------------------------------------------------

    private void OnFolderSelected(object sender, SelectionChangedEventArgs e)
    {
        if (loading || Folders.SelectedItem is null)
        {
            return;
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FolderTagVisibility)));
        Refilter();
        Anim.Enter(Grid, 8, 260);
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        search = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refilter();
    }

    private void OnPeriod(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } chip)
        {
            periodDays = int.Parse(tag);
            Anim.MovePill(PeriodPill, chip, PeriodHost, PeriodPill.Opacity > 0);
            if (IsLoaded)
            {
                Refilter();
            }
            else
            {
                chip.Loaded += (_, _) => Anim.MovePill(PeriodPill, chip, PeriodHost, false);
            }
        }
    }

    // ---- Selection and preview ---------------------------------------------------------------------------

    private List<VideoItem> Selected() => Grid.SelectedItems.Cast<VideoItem>().ToList();

    private void OnGridSelection(object sender, SelectionChangedEventArgs e)
    {
        if (!suspendSelection)
        {
            UpdateSelectionBar(preview: true);
        }
    }

    private void UpdateSelectionBar(bool preview = false)
    {
        var selected = Selected();
        SelectionBar.Visibility = selected.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectionText.Text = selected.Count == 1 ? "1 vidéo sélectionnée" : $"{selected.Count} vidéos sélectionnées";
        if (!preview)
        {
            return;
        }

        if (selected.Count == 1)
        {
            Preview(selected[0]);
        }
        else
        {
            Preview(null);
            PreviewEmptyText.Text = selected.Count == 0 ? "Choisissez une vidéo" : $"{selected.Count} vidéos sélectionnées";
        }
    }

    private void Preview(VideoItem? item)
    {
        if (item == previewed && item is not null)
        {
            return;
        }

        previewed = item;
        if (item is null || !File.Exists(item.Path))
        {
            Player.Close();
            PreviewContent.Visibility = Visibility.Collapsed;
            PreviewEmpty.Visibility = Visibility.Visible;
            return;
        }

        PreviewContent.Visibility = Visibility.Visible;
        PreviewEmpty.Visibility = Visibility.Collapsed;
        Player.Open(item.Path);
        PreviewTime.Text = item.TimeText;
        PreviewDate.Text = item.LongDateText;
        PreviewUnreliable.Visibility = item.Shot.IsReliable ? Visibility.Collapsed : Visibility.Visible;
        PreviewUnreliableText.Text = item.Shot.Source == ShotTimeSource.FileName ? "date tirée du nom, heure inconnue" : "date du fichier, à vérifier";
        PreviewFolder.Text = item.FolderName;
        PreviewName.Text = item.FileName;
        PreviewName.ToolTip = item.Path;
        PreviewSize.Text = string.Join(" · ", new[] { item.DurationText, item.SizeText }.Where(s => s.Length > 0));
        if (item.Thumbnail is not null)
        {
            window.SetAmbient(item.Thumbnail);
        }
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (previewed is not null)
        {
            Player.TogglePlay();
        }
    }

    public bool HandleKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (RepairLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                CloseRepair();
                return true;
            }

            return false;
        }

        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z:
                    Undo(1);
                    return true;
                case Key.F:
                    Search.Focus();
                    Search.SelectAll();
                    return true;
                case Key.A:
                    Grid.SelectAll();
                    return true;
            }

            return false;
        }

        switch (e.Key)
        {
            case Key.Delete:
                TrashSelected();
                return true;
            case Key.Escape:
                Grid.UnselectAll();
                return true;
            case Key.Space:
            case Key.P:
                if (previewed is not null)
                {
                    Player.TogglePlay();
                    return true;
                }

                return false;
            case Key.B:
            case Key.C:
            case Key.G:
            case Key.R:
            case Key.X:
            case Key.M:
            case Key.I:
            case Key.O:
            case Key.F:
                return previewed is not null && Player.HandleKey(e);
            default:
                return false;
        }
    }

    // ---- Moves -------------------------------------------------------------------------------------------

    private void OnMoveMenu(object sender, RoutedEventArgs e)
    {
        var library = AppServices.Current.Library;
        var menu = new ContextMenu { PlacementTarget = MoveButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        menu.Items.Add(MenuFor(library.InboxName, library.InboxPath, ""));
        menu.Items.Add(new Separator());
        foreach (var c in library.Categories())
        {
            menu.Items.Add(MenuFor(c.Name, c.Path, ""));
        }

        menu.IsOpen = true;
    }

    private MenuItem MenuFor(string name, string path, string glyph)
    {
        var item = new MenuItem
        {
            Header = name,
            Icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 13 },
        };
        item.Click += async (_, _) => await MoveSelectedAsync(path, name);
        return item;
    }

    private async Task MoveSelectedAsync(string folder, string name)
    {
        var selected = Selected();
        if (selected.Count == 0)
        {
            return;
        }

        if (previewed is not null && selected.Contains(previewed))
        {
            Preview(null);
        }

        int moved = 0;
        string? error = null;
        suspendSelection = true;
        foreach (var v in selected)
        {
            try
            {
                string target = await MoveWhenReleased(v.Path, folder);
                if (!string.Equals(target, v.Path, StringComparison.OrdinalIgnoreCase))
                {
                    v.MovedTo(target);
                    moved++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                error ??= $"« {v.FileName} » : {ex.Message}";
            }
        }

        suspendSelection = false;
        await LoadAsync();
        if (error is not null)
        {
            window.ShowToast($"{moved} déplacée(s). Échec pour {error}", ToastKind.Error);
        }
        else if (moved > 0)
        {
            // "Annuler" puts the whole group back, not only the last one.
            window.ShowToast(moved == 1 ? $"Déplacée dans {name}" : $"{moved} vidéos déplacées dans {name}", ToastKind.Success,
                "Annuler", () => Undo(moved));
        }
    }

    private static async Task<string> MoveWhenReleased(string file, string folder)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return AppServices.Current.Sorter.Move(file, folder);
            }
            catch (IOException) when (File.Exists(file) && watch.ElapsedMilliseconds < 4000)
            {
                await Task.Delay(120);
            }
        }
    }

    private void OnTrash(object sender, RoutedEventArgs e) => TrashSelected();

    private void TrashSelected()
    {
        var selected = Selected();
        if (selected.Count == 0)
        {
            return;
        }

        if (previewed is not null && selected.Contains(previewed))
        {
            Preview(null);
        }

        int done = 0;
        suspendSelection = true;
        try
        {
            foreach (var v in selected)
            {
                try
                {
                    Sorter.Trash(v.Path);
                    items.Remove(v);
                    done++;
                }
                catch (FileNotFoundException)
                {
                    items.Remove(v);
                }
            }
        }
        finally
        {
            suspendSelection = false;
        }

        UpdateSelectionBar(preview: true);

        foreach (var f in folders)
        {
            f.Count = f.Kind == FolderKind.All
                ? items.Count(v => !IsExport(v, AppServices.Current.Library))
                : items.Count(v => string.Equals(Path.GetDirectoryName(v.Path)?.TrimEnd('\\'), f.Path?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        }

        UpdateEmpty();
        if (done > 0)
        {
            window.ShowToast(done == 1 ? "À la corbeille" : $"{done} vidéos à la corbeille", ToastKind.Trash, "Annuler", () => Undo(done));
        }
    }

    /// <summary>Undoes the last <paramref name="steps"/> actions (a group move or trash is one step per video).</summary>
    private void Undo(int steps)
    {
        int undone = 0;
        try
        {
            for (int i = 0; i < steps; i++)
            {
                if (Sorter.Undo() is null)
                {
                    break;
                }

                undone++;
            }
        }
        catch (IOException ex)
        {
            window.ShowToast(ex.Message, ToastKind.Error);
        }

        if (undone == 0)
        {
            window.ShowToast("Rien à annuler.", ToastKind.Info);
            return;
        }

        window.ShowToast(undone == 1 ? "Annulé" : $"{undone} actions annulées", ToastKind.Info);
        _ = LoadAsync();
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        if (Selected().FirstOrDefault() is { } v && File.Exists(v.Path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{v.Path}\"") { UseShellExecute = true });
        }
    }

    private void OnExport(object sender, RoutedEventArgs e) => window.OpenExport(Player);

    // ---- Name repair -------------------------------------------------------------------------------------

    private async Task PlanRepairsAsync()
    {
        int run = ++repairRun;
        var files = items.Where(i => !IsExport(i, AppServices.Current.Library)).Select(i => i.Path).ToList();
        IReadOnlyList<RepairItem> plan;
        try
        {
            plan = await Task.Run(() => NameRepair.Plan(files));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            LogError(e);
            return;
        }

        if (run != repairRun || RepairLayer.Visibility == Visibility.Visible)
        {
            return; // a newer plan is on its way, or the user is looking at this one
        }

        repairs = plan.Select(p => new RepairRow(p)).ToList();
        RepairButton.Visibility = repairs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RepairCount.Text = repairs.Count.ToString();
    }

    private void OnOpenRepair(object sender, RoutedEventArgs e)
    {
        int shifted = repairs.Count(r => r.Item.Reason == RepairReason.PreviousDay);
        int undated = repairs.Count - shifted;
        var parts = new List<string>();
        if (shifted > 0)
        {
            parts.Add($"{shifted} vidéo{(shifted > 1 ? "s ont" : " a")} la date de la veille dans le nom : filmées entre minuit et 2 h, l'ancien outil les a datées en heure UTC");
        }

        if (undated > 0)
        {
            parts.Add($"{undated} n'{(undated > 1 ? "ont" : "a")} pas de date dans le nom");
        }

        RepairIntro.Text = string.Join(" ; ", parts) + ". La date utilisée est celle enregistrée par la caméra. Rien n'est renommé sans votre accord.";
        RepairList.ItemsSource = repairs;
        RepairLoading.Visibility = Visibility.Collapsed;
        RepairAll.IsChecked = true;
        foreach (var r in repairs)
        {
            r.IsChecked = true;
            r.PropertyChanged += (_, _) => UpdateRepairButton();
        }

        UpdateRepairButton();
        RepairLayer.Visibility = Visibility.Visible;
        RepairLayer.Opacity = 0;
        Anim.Fade(RepairLayer, 1, 200);
        Anim.Enter(RepairCard, 18, 380);
    }

    private void UpdateRepairButton()
    {
        int n = repairs.Count(r => r.IsChecked);
        RepairApplyText.Text = n == 1 ? "Renommer 1 vidéo" : $"Renommer {n} vidéos";
        RepairApply.IsEnabled = n > 0;
    }

    private void OnRepairAll(object sender, RoutedEventArgs e)
    {
        bool on = RepairAll.IsChecked == true;
        foreach (var r in repairs)
        {
            r.IsChecked = on;
        }
    }

    private void OnRepairBackdrop(object sender, MouseButtonEventArgs e) => CloseRepair();

    private void OnCloseRepair(object sender, RoutedEventArgs e) => CloseRepair();

    private void CloseRepair() => Anim.Fade(RepairLayer, 0, 160, () => RepairLayer.Visibility = Visibility.Collapsed);

    private async void OnApplyRepair(object sender, RoutedEventArgs e)
    {
        var chosen = repairs.Where(r => r.IsChecked).Select(r => r.Item).ToList();
        if (previewed is not null && chosen.Any(c => c.Path.Equals(previewed.Path, StringComparison.OrdinalIgnoreCase)))
        {
            Preview(null);
        }

        RepairApply.IsEnabled = false;
        RepairResult result;
        try
        {
            result = await Task.Run(() => NameRepair.Apply(chosen, AppServices.Current.Journal));
            if (result.Failed.Count > 0)
            {
                // The previewed file may take a moment to be released by VLC: one more try for those.
                await Task.Delay(800);
                var failed = result.Failed.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var retry = await Task.Run(() => NameRepair.Apply(chosen.Where(c => failed.Contains(c.Path) && File.Exists(c.Path)),
                    AppServices.Current.Journal));
                result = new RepairResult([.. result.Renamed, .. retry.Renamed], retry.Failed);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogError(ex);
            window.ShowToast("Renommage interrompu : " + ex.Message, ToastKind.Error);
            UpdateRepairButton();
            return;
        }

        CloseRepair();
        SetItems([]);
        await LoadAsync();
        window.ShowToast(result.Failed.Count == 0
                ? $"{result.Renamed.Count} vidéo{(result.Renamed.Count > 1 ? "s renommées" : " renommée")}."
                : $"{result.Renamed.Count} renommée(s), {result.Failed.Count} en échec : {result.Failed[0].Error}",
            result.Failed.Count == 0 ? ToastKind.Success : ToastKind.Error);
    }
}
