using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Guettor.App.Controls;
using Guettor.App.Infrastructure;
using Guettor.Core.Library;
using Guettor.Core.Naming;
using Guettor.Core.Settings;
using Guettor.Core.Sorting;

namespace Guettor.App.Pages;

/// <summary>
/// The sorting desk: the inbox queue on the left, the video in the middle, the folders on the right.
/// One key moves the video to a folder (or to the recycle bin) and the next one starts at once.
/// </summary>
public partial class SortPage : UserControl, IPage, IVideoPage
{
    private readonly MainWindow window;
    private readonly ObservableCollection<VideoItem> queue = [];
    private readonly ObservableCollection<CategoryTile> tiles = [];
    private readonly DispatcherTimer watchDebounce = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer blink = new() { Interval = TimeSpan.FromSeconds(4.2) };
    private FileSystemWatcher? watcher;
    private VideoItem? current;
    private CategoryTile? awaitingKeyFor;

    // Files whose move is still waiting for VLC to let go: a reload must not list them again.
    private readonly HashSet<string> moving = new(StringComparer.OrdinalIgnoreCase);
    private bool shown;
    private bool loaded;

    public SortPage(MainWindow window)
    {
        this.window = window;
        InitializeComponent();
        Queue.ItemsSource = queue;
        Categories.ItemsSource = tiles;
        watchDebounce.Tick += (_, _) =>
        {
            watchDebounce.Stop();
            Reload(keepCurrent: true);
        };
        blink.Tick += (_, _) => Blink();
        AppServices.Current.SettingsChanged += OnSettingsChanged;
        AppServices.Current.Sorter.RecycleFailed += (file, error) => Dispatcher.BeginInvoke(() =>
            window.ShowToast($"« {Path.GetFileName(file)} » n'a pas pu aller à la corbeille : {error}", ToastKind.Error));
        Loaded += (_, _) =>
        {
            if (!loaded)
            {
                loaded = true;
                Reload(keepCurrent: false);
            }
        };
    }

    private VideoLibrary Library => AppServices.Current.Library;

    private Sorter Sorter => AppServices.Current.Sorter;

    public PlayerView? ActivePlayer => current is not null ? Player : null;

    public void OnShown()
    {
        shown = true;
        if (loaded)
        {
            Reload(keepCurrent: true);
        }

        Focus();
    }

    public void OnHidden()
    {
        shown = false;
        Player.Player.Pause();
        awaitingKeyFor = null;
    }

    public void Shutdown()
    {
        watcher?.Dispose();
        Player.Player.Dispose();
    }

    private void OnSettingsChanged()
    {
        if (loaded)
        {
            Reload(keepCurrent: true);
        }
    }

    // ---- Loading ---------------------------------------------------------------------------------------

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload(keepCurrent: true);

    /// <summary>Re-reads the inbox and the folders. New files join the queue; gone files leave it.</summary>
    public void Reload(bool keepCurrent)
    {
        var library = Library;
        Watch(library.InboxPath);
        LoadCategories(library);

        var files = Directory.Exists(library.InboxPath) ? VideoLibrary.Videos(library.InboxPath) : [];
        var wanted = files.Where(f => !Sorter.IsPendingTrash(f) && !moving.Contains(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in queue.Where(i => !wanted.Contains(i.Path)).ToList())
        {
            queue.Remove(gone);
        }

        var known = queue.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = new List<VideoItem>();
        foreach (string file in wanted.Where(f => !known.Contains(f)))
        {
            var item = new VideoItem(file);
            Insert(item);
            added.Add(item);
        }

        // Only new files and files still being written need the (file-opening) completeness check.
        foreach (var item in queue.Where(i => i.IsBusy || added.Contains(i)))
        {
            bool busy = !FileState.IsComplete(item.Path) && item != current;
            if (item.IsBusy && !busy)
            {
                item.Refresh();
            }

            item.IsBusy = busy;
        }

        foreach (var item in queue)
        {
            _ = item.LoadThumbnailAsync();
        }

        UpdateUndated();
        UpdateCounts();
        if (keepCurrent && current is not null && queue.Contains(current))
        {
            Queue.SelectedItem = current;
            return;
        }

        var first = queue.FirstOrDefault(i => !i.IsBusy);
        if (first is null)
        {
            Show(null);
        }
        else
        {
            Queue.SelectedItem = first;
        }
    }

    /// <summary>Keeps the queue in filming order.</summary>
    private void Insert(VideoItem item)
    {
        int i = 0;
        while (i < queue.Count && queue[i].Shot.Value <= item.Shot.Value)
        {
            i++;
        }

        queue.Insert(i, item);
    }

    private void Watch(string inbox)
    {
        if (watcher?.Path.Equals(inbox, StringComparison.OrdinalIgnoreCase) == true)
        {
            return;
        }

        watcher?.Dispose();
        watcher = null;
        if (!Directory.Exists(inbox))
        {
            return;
        }

        watcher = new FileSystemWatcher(inbox)
        {
            // LastWrite catches a file another program is still copying in, so it leaves "busy" when done.
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
            IncludeSubdirectories = false,
        };
        FileSystemEventHandler changed = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            watchDebounce.Stop();
            watchDebounce.Start();
        });
        watcher.Created += changed;
        watcher.Deleted += changed;
        watcher.Changed += changed;
        watcher.Renamed += (s, e) => changed(s, e);
        watcher.EnableRaisingEvents = true;
    }

    private void LoadCategories(VideoLibrary library)
    {
        var categories = Directory.Exists(library.Root) ? library.Categories() : [];
        var saved = AppServices.Current.Settings.Shortcuts;
        var keys = ShortcutAssigner.Assign(categories, saved);
        // Folders that are missing right now (drive unplugged, folder renamed for a while) keep their key.
        foreach (var (name, key) in saved)
        {
            if (!keys.ContainsKey(name) && !keys.ContainsValue(key.ToUpperInvariant()) && ShortcutAssigner.IsValidKey(key))
            {
                keys[name] = key.ToUpperInvariant();
            }
        }

        if (Directory.Exists(library.Root) && !SameKeys(keys, saved))
        {
            AppServices.Current.SettingsChanged -= OnSettingsChanged;
            AppServices.Current.Update(s => s with { Shortcuts = keys });
            AppServices.Current.SettingsChanged += OnSettingsChanged;
        }

        // Update in place so the tiles do not flicker on every refresh.
        var ordered = categories
            .OrderBy(c => KeyOrder(keys.GetValueOrDefault(c.Name)))
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        bool sameSet = ordered.Count == tiles.Count && ordered.Select(c => c.Name).SequenceEqual(tiles.Select(t => t.Name));
        if (sameSet)
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                tiles[i].Count = ordered[i].Count;
                tiles[i].Key = keys.GetValueOrDefault(ordered[i].Name) ?? "";
            }
        }
        else
        {
            tiles.Clear();
            foreach (var c in ordered)
            {
                tiles.Add(new CategoryTile(c.Name, c.Path, keys.GetValueOrDefault(c.Name) ?? "", c.Count));
            }
        }

        ShortcutList.ItemsSource = BuildShortcutHelp();
    }

    private static bool SameKeys(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && string.Equals(v, kv.Value, StringComparison.OrdinalIgnoreCase));

    private static string KeyOrder(string? key) =>
        key is null or "" ? "~" : char.IsAsciiDigit(key[0]) ? "0" + key : "1" + key;

    private void UpdateCounts()
    {
        QueueCount.Text = queue.Count.ToString();
        window.SetSortCount(queue.Count);
        bool empty = queue.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        Workspace.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyUndo.Visibility = empty && Sorter.UndoCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = Sorter.UndoCount > 0;
        if (empty)
        {
            blink.Start();
        }
        else
        {
            blink.Stop();
        }
    }

    private void UpdateUndated()
    {
        int undated = queue.Count(i => !i.HasDateInName && !i.IsBusy);
        UndatedBanner.Visibility = undated > 0 ? Visibility.Visible : Visibility.Collapsed;
        UndatedText.Text = undated == 1
            ? "1 vidéo n'a pas la date dans son nom."
            : $"{undated} vidéos n'ont pas la date dans leur nom.";
    }

    // ---- Showing a video ----------------------------------------------------------------------------

    private void OnQueueSelection(object sender, SelectionChangedEventArgs e)
    {
        if (Queue.SelectedItem is VideoItem { IsBusy: true } busy)
        {
            Queue.SelectedItem = current is not null && queue.Contains(current) ? current : null;
            window.ShowToast($"« {busy.FileName} » est encore en cours de copie.", ToastKind.Info);
            return;
        }

        if (Queue.SelectedItem is VideoItem item && item != current)
        {
            Show(item);
        }
    }

    private void Show(VideoItem? item)
    {
        current = item;
        if (item is null)
        {
            Player.Close();
            window.SetAmbient(null);
            UpdateCounts();
            return;
        }

        if (!File.Exists(item.Path))
        {
            Reload(keepCurrent: false);
            return;
        }

        Player.Open(item.Path);
        if (shown)
        {
            Focus();
        }

        Queue.ScrollIntoView(item);
        TimeTitle.Text = item.TimeText;
        DateTitle.Text = item.LongDateText;
        UnreliableChip.Visibility = item.Shot.IsReliable ? Visibility.Collapsed : Visibility.Visible;
        UnreliableText.Text = item.Shot.Source == ShotTimeSource.FileName
            ? "date tirée du nom, heure inconnue"
            : "date du fichier, à vérifier";
        TimeTitle.Text = item.Shot.Source == ShotTimeSource.FileName ? "--:--" : item.TimeText;
        bool night = item.IsNight;
        DayNightIcon.Text = night ? "" : "";
        DayNightIcon.Foreground = night ? new SolidColorBrush(Color.FromRgb(0x9F, 0xB4, 0xD8)) : (Brush)FindResource("Amber");
        DayNightBadge.Background = night ? new SolidColorBrush(Color.FromArgb(0x2A, 0x9F, 0xB4, 0xD8)) : (Brush)FindResource("AmberSoft");
        IndexText.Text = $"{queue.IndexOf(item) + 1} / {queue.Count}";
        FileText.Text = string.Join(" · ", new[] { item.FileName, item.DurationText, item.SizeText }.Where(s => s.Length > 0));
        Anim.Enter(Header, 6, 280);
        Player.Overlay = null;

        if (item.Thumbnail is not null)
        {
            window.SetAmbient(item.Thumbnail);
        }
        else
        {
            _ = SetAmbientWhenReady(item);
        }
    }

    private async Task SetAmbientWhenReady(VideoItem item)
    {
        await item.LoadThumbnailAsync();
        if (current == item)
        {
            window.SetAmbient(item.Thumbnail);
        }
    }

    /// <summary>The next sortable video after <paramref name="item"/> (wrapping), or null.</summary>
    private VideoItem? NextAfter(VideoItem item, int direction = 1)
    {
        int start = queue.IndexOf(item);
        for (int step = 1; step < queue.Count; step++)
        {
            var candidate = queue[((start + direction * step) % queue.Count + queue.Count) % queue.Count];
            if (!candidate.IsBusy && candidate != item)
            {
                return candidate;
            }
        }

        return null;
    }

    // ---- Keys ------------------------------------------------------------------------------------------

    public bool HandleKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (NewFolderPopup.IsOpen)
        {
            return false;
        }

        // A held key must not file or trash one video after another.
        if (e.IsRepeat && (KeyText(key) is not null || key is Key.Delete or Key.Back or Key.Space or Key.N))
        {
            return true;
        }

        if (mods == ModifierKeys.Control && key == Key.Z)
        {
            Undo();
            return true;
        }

        if (awaitingKeyFor is not null)
        {
            if (key == Key.Escape)
            {
                awaitingKeyFor = null;
                window.HideToast();
                return true;
            }

            if (KeyText(key) is { } chosen)
            {
                AssignKey(awaitingKeyFor, chosen);
                return true;
            }

            return false;
        }

        if (queue.Count == 0)
        {
            return false;
        }

        // On an AZERTY keyboard the digits are typed with or without Shift: both classify.
        if (mods is ModifierKeys.None or ModifierKeys.Shift && KeyText(key) is { } typed
            && (mods == ModifierKeys.None || char.IsAsciiDigit(typed[0]))
            && tiles.FirstOrDefault(t => t.Key.Equals(typed, StringComparison.OrdinalIgnoreCase)) is { } tile)
        {
            Classify(tile);
            return true;
        }

        if (mods == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.Delete:
                case Key.Back:
                    TrashCurrent();
                    return true;
                case Key.Space:
                    Skip(1);
                    return true;
                case Key.Down:
                    Skip(1);
                    return true;
                case Key.Up:
                    Skip(-1);
                    return true;
                case Key.N:
                    OpenNewFolder();
                    return true;
                case Key.F5:
                    Reload(keepCurrent: true);
                    return true;
            }

        }

        return Player.HandleKey(e);
    }

    /// <summary>"1".."9" or "A".."Z" for a key that can be a folder shortcut, else null.</summary>
    private static string? KeyText(Key key)
    {
        if (key is >= Key.D1 and <= Key.D9)
        {
            return ((char)('1' + (key - Key.D1))).ToString();
        }

        if (key is >= Key.NumPad1 and <= Key.NumPad9)
        {
            return ((char)('1' + (key - Key.NumPad1))).ToString();
        }

        if (key is >= Key.A and <= Key.Z)
        {
            string letter = ((char)('A' + (key - Key.A))).ToString();
            return ShortcutAssigner.Reserved.Contains(letter) ? null : letter;
        }

        return null;
    }

    // ---- Sorting ---------------------------------------------------------------------------------------

    private void OnCategory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategoryTile tile })
        {
            Classify(tile);
        }
    }

    private void OnTrash(object sender, RoutedEventArgs e) => TrashCurrent();

    private void OnSkip(object sender, RoutedEventArgs e) => Skip(1);

    private void OnUndo(object sender, RoutedEventArgs e) => Undo();

    private void Skip(int direction)
    {
        if (current is not null && NextAfter(current, direction) is { } next)
        {
            Queue.SelectedItem = next;
        }
    }

    private async void Classify(CategoryTile tile)
    {
        if (current is not { } item)
        {
            return;
        }

        var picture = Player.Snapshot() ?? item.Thumbnail;
        var target = Categories.ItemContainerGenerator.ContainerFromItem(tile) as FrameworkElement;
        var next = NextAfter(item);
        Leave(item, next);
        if (target is not null)
        {
            window.Fly(picture, Player.StageElement, target, landed: () =>
            {
                if (VisualChild<Border>(target, "Card") is { } card)
                {
                    Anim.Flash(card, Color.FromArgb(0x60, 0xB8, 0xE6, 0x8F));
                }

                if (VisualChild<TextBlock>(target, "CountText") is { } count)
                {
                    Anim.Bump(count, 1.4);
                }
            });
        }

        moving.Add(item.Path);
        try
        {
            string moved = await MoveWhenReleased(item.Path, tile.Path);
            tile.Count++;
            LastAction.Text = $"« {Path.GetFileName(moved)} » → {tile.Name}";
            window.ShowToast($"Classée dans {tile.Name}", ToastKind.Success, "Annuler", Undo, "Ctrl+Z");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            moving.Remove(item.Path);
            Comeback(item);
            window.ShowToast($"Impossible de déplacer « {item.FileName} » : {ex.Message}", ToastKind.Error);
        }
        finally
        {
            moving.Remove(item.Path);
        }

        UpdateCounts();
    }

    private void TrashCurrent()
    {
        if (current is not { } item)
        {
            return;
        }

        var picture = Player.Snapshot() ?? item.Thumbnail;
        var next = NextAfter(item);
        try
        {
            Sorter.Trash(item.Path);
        }
        catch (FileNotFoundException)
        {
            Reload(keepCurrent: false);
            return;
        }

        Leave(item, next);
        window.Fly(picture, Player.StageElement, TrashButton, toTrash: true);
        LastAction.Text = $"« {item.FileName} » → corbeille";
        window.ShowToast("À la corbeille", ToastKind.Trash, "Annuler", Undo, "Ctrl+Z");
        UpdateCounts();
    }

    /// <summary>Takes the video out of the queue and starts the next one (which also releases the file).</summary>
    private void Leave(VideoItem item, VideoItem? next)
    {
        if (next is not null)
        {
            Queue.SelectedItem = next;
        }
        else
        {
            Show(null);
        }

        queue.Remove(item);
        if (current is not null)
        {
            IndexText.Text = $"{queue.IndexOf(current) + 1} / {queue.Count}";
        }

        UpdateUndated();
        UpdateCounts();
    }

    /// <summary>Puts a video back in the queue and shows it (after an undo or a failed move).</summary>
    private void Comeback(VideoItem item)
    {
        if (!queue.Contains(item))
        {
            Insert(item);
        }

        Queue.SelectedItem = item;
        if (current != item)
        {
            Show(item);
        }

        UpdateUndated();
        UpdateCounts();
    }

    /// <summary>VLC lets go of the previous file a moment after the next one starts: retry briefly.</summary>
    private async Task<string> MoveWhenReleased(string file, string folder)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return Sorter.Move(file, folder);
            }
            catch (IOException) when (File.Exists(file) && watch.ElapsedMilliseconds < 4000)
            {
                await Task.Delay(120);
            }
        }
    }

    private void Undo()
    {
        // Where the file is before the undo tells which folder loses it.
        var before = Sorter.LastStep;
        SortStep? step;
        try
        {
            step = Sorter.Undo();
        }
        catch (FileNotFoundException ex)
        {
            window.ShowToast(ex.Message, ToastKind.Error);
            UpdateCounts();
            return;
        }
        catch (IOException ex)
        {
            window.ShowToast("La vidéo est utilisée par un autre programme : " + ex.Message, ToastKind.Error);
            return;
        }

        if (step is null)
        {
            window.ShowToast("Rien à annuler.", ToastKind.Info);
            return;
        }

        if (step.Action == SortAction.Move && before is not null)
        {
            string from = Path.GetDirectoryName(before.CurrentPath)!;
            if (tiles.FirstOrDefault(t => SameFolder(t.Path, from)) is { } tile)
            {
                tile.Count = Math.Max(0, tile.Count - 1);
            }

            string folder = Path.GetDirectoryName(step.CurrentPath)!;
            if (!SameFolder(folder, Library.InboxPath))
            {
                window.ShowToast($"Remise dans « {Path.GetFileName(folder)} ».", ToastKind.Info);
                UpdateCounts();
                return;
            }
        }

        var existing = queue.FirstOrDefault(i => i.Path.Equals(step.CurrentPath, StringComparison.OrdinalIgnoreCase));
        var item = existing ?? new VideoItem(step.CurrentPath);
        _ = item.LoadThumbnailAsync();
        Comeback(item);
        LastAction.Text = "Annulé : " + item.FileName;
        window.ShowToast(step.Action == SortAction.Trash ? "Sortie de la corbeille" : "Remise dans « À trier »", ToastKind.Info);
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    // ---- Folders and keys ---------------------------------------------------------------------------

    private void OnNewFolder(object sender, RoutedEventArgs e) => OpenNewFolder();

    private void OpenNewFolder()
    {
        NewFolderTitle.Text = current is null ? "Nouveau dossier" : "Nouveau dossier · la vidéo y sera classée";
        NewFolderName.Text = "";
        NewFolderError.Visibility = Visibility.Collapsed;
        NewFolderPopup.IsOpen = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            NewFolderName.Focus();
            Keyboard.Focus(NewFolderName);
        });
    }

    private void OnNewFolderKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            NewFolderPopup.IsOpen = false;
            Focus();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        // Windows drops trailing dots and spaces: the folder must be found under the name it gets.
        string name = NewFolderName.Text.Trim().TrimEnd('.', ' ');
        string? error = name.Length == 0 ? "Donnez un nom au dossier."
            : name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Ce nom contient un caractère interdit (\\ / : * ? \" < > |)."
            : IsDeviceName(name) ? "Windows réserve ce nom."
            : name.StartsWith('.') || name.Equals(Library.InboxName, StringComparison.OrdinalIgnoreCase)
                || name.Equals(Library.ExportName, StringComparison.OrdinalIgnoreCase) ? "Ce nom est réservé."
            : null;
        if (error is not null)
        {
            NewFolderError.Text = error;
            NewFolderError.Visibility = Visibility.Visible;
            return;
        }

        string path = Path.Combine(Library.Root, name);
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NewFolderError.Text = ex.Message;
            NewFolderError.Visibility = Visibility.Visible;
            return;
        }

        NewFolderPopup.IsOpen = false;
        Focus();
        LoadCategories(Library);
        var tile = tiles.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (tile is not null && current is not null)
        {
            Classify(tile);
        }
        else if (tile is not null)
        {
            window.ShowToast($"Dossier « {name} » créé (touche {tile.Key}).");
        }
    }

    private static bool IsDeviceName(string name)
    {
        string stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsAsciiDigit(stem[3]);
    }

    private void OnChangeKey(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategoryTile tile })
        {
            awaitingKeyFor = tile;
            window.ShowToast($"Appuyez sur la nouvelle touche pour « {tile.Name} » (Échap pour annuler).", ToastKind.Info);
        }
    }

    private void AssignKey(CategoryTile tile, string key)
    {
        awaitingKeyFor = null;
        var keys = new Dictionary<string, string>(AppServices.Current.Settings.Shortcuts, StringComparer.OrdinalIgnoreCase);
        // The folder that had this key takes the old key of this one: a swap, nothing is lost.
        var owner = keys.FirstOrDefault(kv => kv.Value.Equals(key, StringComparison.OrdinalIgnoreCase)).Key;
        if (owner is not null && !owner.Equals(tile.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (keys.TryGetValue(tile.Name, out var old))
            {
                keys[owner] = old;
            }
            else
            {
                keys.Remove(owner);
            }
        }

        keys[tile.Name] = key;
        AppServices.Current.Update(s => s with { Shortcuts = keys });
        window.ShowToast($"« {tile.Name} » : touche {key}" + (owner is not null && owner != tile.Name ? $" (échangée avec « {owner} »)" : ""));
    }

    private void OnOpenCategory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CategoryTile tile } && Directory.Exists(tile.Path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{tile.Path}\"") { UseShellExecute = true });
        }
    }

    private void OnShortcuts(object sender, RoutedEventArgs e) => ShortcutsPopup.IsOpen = !ShortcutsPopup.IsOpen;

    private static List<KeyValuePair<string, string>> BuildShortcutHelp() =>
    [
        new("1–9, lettres", "Classer dans le dossier"),
        new("Suppr", "Rien : à la corbeille"),
        new("Espace / ↓", "Passer à la suivante"),
        new("↑", "Revenir à la précédente"),
        new("Ctrl+Z", "Annuler"),
        new("P ou clic", "Lecture / pause"),
        new("← →", "Reculer / avancer de 5 s"),
        new("Maj+← →", "Image par image"),
        new("− +", "Vitesse"),
        new("B · Maj+B", "Plus / moins lumineux"),
        new("C · Maj+C", "Plus / moins de contraste"),
        new("G · Maj+G", "Déboucher les ombres"),
        new("X", "Réglage suivant (Nuit, Nuit+)"),
        new("R", "Image d'origine"),
        new("M", "Son"),
        new("I · O", "Début / fin du passage à exporter"),
        new("Ctrl+E", "Exporter en MP4"),
        new("Ctrl+S", "Enregistrer l'image affichée"),
        new("N", "Nouveau dossier"),
    ];

    // ---- Undated names ---------------------------------------------------------------------------------

    private void OnRenameUndated(object sender, RoutedEventArgs e)
    {
        var plan = NameRepair.Plan(queue.Where(i => !i.IsBusy).Select(i => i.Path))
            .Where(p => p.Reason == RepairReason.MissingDate)
            .ToList();
        if (plan.Count == 0)
        {
            UpdateUndated();
            return;
        }

        string? playing = current?.Path;
        bool releasePlayer = playing is not null && plan.Any(p => p.Path.Equals(playing, StringComparison.OrdinalIgnoreCase));
        if (releasePlayer)
        {
            Player.Close();
            current = null;
        }

        var result = NameRepair.Apply(plan, AppServices.Current.Journal);
        queue.Clear();
        Reload(keepCurrent: false);
        window.ShowToast(result.Failed.Count == 0
            ? $"{result.Renamed.Count} vidéo(s) renommée(s) avec leur date de tournage."
            : $"{result.Renamed.Count} renommée(s), {result.Failed.Count} en échec : {result.Failed[0].Error}",
            result.Failed.Count == 0 ? ToastKind.Success : ToastKind.Error);
    }

    // ---- Empty state -------------------------------------------------------------------------------------

    private void OnGoImport(object sender, RoutedEventArgs e) => window.GoToImport();

    private void OnGoExplore(object sender, RoutedEventArgs e) => window.GoToExplorer();

    private void Blink()
    {
        var a = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(260) };
        a.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0.08, System.Windows.Media.Animation.KeyTime.FromPercent(0.45)));
        a.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(1, System.Windows.Media.Animation.KeyTime.FromPercent(1)));
        EyesScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    private static T? VisualChild<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t && t.Name == name)
            {
                return t;
            }

            if (VisualChild<T>(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
