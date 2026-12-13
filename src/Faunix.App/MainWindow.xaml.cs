using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Faunix.App.Controls;
using Faunix.App.Infrastructure;
using Faunix.App.Pages;

namespace Faunix.App;

public enum ToastKind
{
    Success,
    Info,
    Trash,
    Error,
}

/// <summary>A page of the window: told when it shows or hides, offered the keys first.</summary>
public interface IPage
{
    void OnShown();
    void OnHidden();
    bool HandleKey(KeyEventArgs e);
}

/// <summary>A page that shows a video: Ctrl+E and Ctrl+S act on its player.</summary>
public interface IVideoPage
{
    PlayerView? ActivePlayer { get; }
}

public partial class MainWindow : Window
{
    private readonly ImportPage importPage;
    private readonly SortPage sortPage;
    private readonly ExplorerPage explorerPage;
    private readonly SettingsPage settingsPage;
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private FrameworkElement? current;
    private Action? toastAction;
    private bool ambientOnA;

    public MainWindow()
    {
        InitializeComponent();
        importPage = new ImportPage(this);
        sortPage = new SortPage(this);
        explorerPage = new ExplorerPage(this);
        settingsPage = new SettingsPage(this);
        foreach (var page in new FrameworkElement[] { importPage, sortPage, explorerPage, settingsPage })
        {
            page.Visibility = Visibility.Collapsed;
            PageHost.Children.Add(page);
        }

        toastTimer.Tick += (_, _) => HideToast();
        SourceInitialized += (_, _) => Native.StyleWindow(new WindowInteropHelper(this).Handle, 0x00302B26, 0x000C0E0A);
        StateChanged += (_, _) => OnStateChanged();
        Loaded += (_, _) => OnLoaded();
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        // Keys go to the focused element: without one, none of the shortcuts would work.
        Activated += (_, _) => FocusPage();
        AppServices.Current.SettingsChanged += UpdateRoot;
        UpdateRoot();
    }

    public SortPage Sorter => sortPage;

    private bool stopping;

    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Export.IsRunning && !stopping)
        {
            // Stop ffmpeg and delete its partial file first, then close for real.
            e.Cancel = true;
            stopping = true;
            await Export.StopAsync();
            Close();
            return;
        }

        fullscreen?.Close();
        sortPage.Shutdown();
    }

    private void OnLoaded()
    {
        // Straight to sorting when there is something to sort, else to the import.
        bool hasWork = Core.Library.VideoLibrary.Videos(AppServices.Current.Library.InboxPath).Count > 0;
        (hasWork ? NavSort : NavImport).IsChecked = true;
        if (!System.IO.Directory.Exists(AppServices.Current.Settings.Root))
        {
            ShowSettings();
            ShowToast("Choisissez le dossier où sont rangées les vidéos.", ToastKind.Info);
        }
    }

    public void GoToSort() => NavSort.IsChecked = true;

    public void GoToImport() => NavImport.IsChecked = true;

    public void GoToExplorer() => NavExplore.IsChecked = true;

    public void SetSortCount(int count)
    {
        SortBadgeText.Text = count.ToString();
        bool show = count > 0;
        if (show && SortBadge.Visibility != Visibility.Visible)
        {
            SortBadge.Visibility = Visibility.Visible;
            Anim.Bump(SortBadge, 1.3);
        }
        else if (!show)
        {
            SortBadge.Visibility = Visibility.Collapsed;
        }

        // The pill must follow the tab's new width.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MovePillTo(SelectedTab(), animate: false));
    }

    private RadioButton? SelectedTab() =>
        NavImport.IsChecked == true ? NavImport : NavSort.IsChecked == true ? NavSort : NavExplore.IsChecked == true ? NavExplore : null;

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton tab)
        {
            return;
        }

        MovePillTo(tab, animate: current is not null);
        Show(tab == NavImport ? importPage : tab == NavSort ? sortPage : explorerPage);
    }

    private void MovePillTo(RadioButton? tab, bool animate)
    {
        if (tab is null)
        {
            Anim.Fade(NavPill, 0, 150);
            return;
        }

        if (!tab.IsLoaded)
        {
            tab.Loaded += (_, _) => Anim.MovePill(NavPill, tab, NavHost, false);
            return;
        }

        if (NavPill.Opacity < 1)
        {
            Anim.MovePill(NavPill, tab, NavHost, false);
            NavPill.BeginAnimation(OpacityProperty, null);
            Anim.Fade(NavPill, 1, 150);
            return;
        }

        Anim.MovePill(NavPill, tab, NavHost, animate);
    }

    private void OnSettings(object sender, RoutedEventArgs e) => ShowSettings();

    public void ShowSettings()
    {
        NavImport.IsChecked = NavSort.IsChecked = NavExplore.IsChecked = false;
        MovePillTo(null, true);
        Show(settingsPage);
    }

    private void Show(FrameworkElement page)
    {
        if (page == current)
        {
            return;
        }

        var previous = current;
        current = page;
        if (previous is not null)
        {
            (previous as IPage)?.OnHidden();
            Anim.Fade(previous, 0, 140, () =>
            {
                if (current != previous)
                {
                    previous.Visibility = Visibility.Collapsed;
                }
            });
        }

        page.Visibility = Visibility.Visible;
        page.BeginAnimation(OpacityProperty, null);
        Anim.Enter(page, 10, 340, previous is null ? 0 : 90);
        (page as IPage)?.OnShown();
        FocusPage();
    }

    private void FocusPage() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (current is not null && (Keyboard.FocusedElement is not DependencyObject focused || !IsAncestorOf(focused)
            || focused is ButtonBase))
        {
            current.Focus();
            Keyboard.Focus(current);
        }
    });

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Export.IsOpen)
        {
            bool typing = Keyboard.FocusedElement is TextBox && Export.IsKeyboardFocusWithin;
            if (!typing || e.Key is Key.Escape)
            {
                e.Handled = Export.HandleKey(e);
            }

            return;
        }

        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Escape)
            {
                Keyboard.ClearFocus();
                FocusManager.SetFocusedElement(this, this);
                e.Handled = true;
            }

            return;
        }

        // Ctrl+1/2/3 switch screens (with or without Shift: AZERTY digits).
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)
            && (e.Key is Key.D1 or Key.NumPad1 or Key.D2 or Key.NumPad2 or Key.D3 or Key.NumPad3))
        {
            (e.Key is Key.D1 or Key.NumPad1 ? NavImport : e.Key is Key.D2 or Key.NumPad2 ? NavSort : NavExplore).IsChecked = true;
            e.Handled = true;
            return;
        }

        // Ctrl+E exports, Ctrl+S saves the picture on screen, from any screen with a video.
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.E or Key.S
            && current is IVideoPage { ActivePlayer: { } player })
        {
            if (e.IsRepeat)
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Key.E)
            {
                OpenExport(player);
            }
            else if (player.ExportRequest() is { } r)
            {
                _ = ExportDialog.Capture(this, r);
            }

            e.Handled = true;
            return;
        }

        // F11: full screen from any screen with a video (F too, when the page does not use it).
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F11 && current is IVideoPage { ActivePlayer: { } shown })
        {
            ToggleFullscreen(shown);
            e.Handled = true;
            return;
        }

        if (current is IPage page && page.HandleKey(e))
        {
            e.Handled = true;
        }
    }

    private FullscreenWindow? fullscreen;

    /// <summary>Shows <paramref name="player"/> over the whole screen, or brings it back.</summary>
    public void ToggleFullscreen(PlayerView player)
    {
        if (fullscreen is not null)
        {
            fullscreen.Close();
            return;
        }

        if (player.Player.Source is null)
        {
            return;
        }

        var window = new FullscreenWindow(this, player);
        window.Closed += (_, _) =>
        {
            fullscreen = null;
            Activate();
            // Ctrl+E leaves full screen then opens the export sheet: leave the focus to the sheet.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!Export.IsOpen)
                {
                    FocusPage();
                }
            });
        };

        try
        {
            window.Show();
            fullscreen = window;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            window.Restore();
            ShowToast("Impossible de passer en plein écran.", ToastKind.Error);
        }
    }

    /// <summary>Opens the export sheet for what <paramref name="player"/> shows.</summary>
    public void OpenExport(PlayerView player)
    {
        if (player.ExportRequest() is not { } request)
        {
            ShowToast("Choisissez d'abord une vidéo.", ToastKind.Info);
            return;
        }

        player.Player.Pause();
        Export.Open(request);
    }

    // ---- Ambient background -------------------------------------------------------------------------

    /// <summary>Cross-fades the blurred background to a new picture (null fades it out).</summary>
    public void SetAmbient(ImageSource? source)
    {
        var incoming = ambientOnA ? AmbientB : AmbientA;
        var outgoing = ambientOnA ? AmbientA : AmbientB;
        if (source is not null && ReferenceEquals((ambientOnA ? AmbientA : AmbientB).Source, source))
        {
            return;
        }

        ambientOnA = !ambientOnA;
        incoming.Source = source;
        Anim.Fade(incoming, source is null ? 0 : 0.85, 900);
        Anim.Fade(outgoing, 0, 900);
        if (source is not null)
        {
            // A slow drift keeps the light alive.
            var scale = (ScaleTransform)incoming.RenderTransform;
            var drift = new DoubleAnimation(1.3, 1.42, TimeSpan.FromSeconds(24))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = Anim.InOut,
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, drift);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, drift);
        }
    }

    // ---- Toast -------------------------------------------------------------------------------------

    public void ShowToast(string message, ToastKind kind = ToastKind.Success, string? actionLabel = null,
        Action? action = null, string? actionKey = null)
    {
        ToastText.Text = message;
        (string glyph, Brush fg, Brush bg) = kind switch
        {
            ToastKind.Trash => ("", (Brush)FindResource("Danger"), (Brush)FindResource("DangerSoft")),
            ToastKind.Error => ("", (Brush)FindResource("Danger"), (Brush)FindResource("DangerSoft")),
            ToastKind.Info => ("", (Brush)FindResource("Amber"), (Brush)FindResource("AmberSoft")),
            _ => ("", (Brush)FindResource("Accent"), (Brush)FindResource("AccentSoft")),
        };
        ToastIcon.Text = glyph;
        ToastIcon.Foreground = fg;
        ToastIconBg.Background = bg;
        toastAction = action;
        ToastAction.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        ToastActionText.Text = actionLabel ?? "";
        ToastActionKey.Visibility = actionKey is null ? Visibility.Collapsed : Visibility.Visible;
        ToastActionKeyText.Text = actionKey ?? "";
        Toast.IsHitTestVisible = true;

        var t = (TranslateTransform)Toast.RenderTransform;
        if (Toast.Opacity < 0.5)
        {
            t.BeginAnimation(TranslateTransform.YProperty, Anim.To(0, 380, Anim.Back, 22));
        }
        else
        {
            Anim.Bump(ToastIconBg, 1.25);
        }

        Anim.Fade(Toast, 1, 200);
        toastTimer.Stop();
        toastTimer.Interval = TimeSpan.FromSeconds(kind == ToastKind.Error ? 7 : 4.5);
        toastTimer.Start();
    }

    public void HideToast()
    {
        toastTimer.Stop();
        Toast.IsHitTestVisible = false;
        Anim.Fade(Toast, 0, 260);
        ((TranslateTransform)Toast.RenderTransform).BeginAnimation(TranslateTransform.YProperty, Anim.To(12, 260));
    }

    private void OnToastAction(object sender, RoutedEventArgs e)
    {
        var action = toastAction;
        HideToast();
        action?.Invoke();
    }

    // ---- Chrome ------------------------------------------------------------------------------------

    private void UpdateRoot() => RootText.Text = AppServices.Current.Settings.Root;

    private void OnStateChanged()
    {
        // A maximised WindowChrome window overhangs the screen by its resize border.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Flies a picture from one element's bounds to another's, shrinking and fading.</summary>
    public void Fly(ImageSource? picture, FrameworkElement from, FrameworkElement to, bool toTrash = false, Action? landed = null)
    {
        if (picture is null || !from.IsVisible || !to.IsVisible)
        {
            landed?.Invoke();
            return;
        }

        var start = from.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
        var target = to.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, to.ActualWidth, to.ActualHeight));
        // Keep the picture's aspect inside the source frame.
        double aspect = picture.Width / Math.Max(1, picture.Height);
        double w = Math.Min(start.Width, start.Height * aspect), h = w / aspect;
        start = new Rect(start.X + (start.Width - w) / 2, start.Y + (start.Height - h) / 2, w, h);
        double endW = Math.Min(target.Width * 0.7, 120), endH = endW / aspect;
        var end = new Rect(target.X + (target.Width - endW) / 2, target.Y + (target.Height - endH) / 2, endW, endH);

        var image = new Border
        {
            Width = start.Width,
            Height = start.Height,
            CornerRadius = new CornerRadius(16),
            Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill },
            BorderBrush = (Brush)FindResource(toTrash ? "Danger" : "Accent"),
            BorderThickness = new Thickness(0),
            Effect = (System.Windows.Media.Effects.Effect)FindResource("SoftShadow"),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(0),
        };
        Canvas.SetLeft(image, start.X);
        Canvas.SetTop(image, start.Y);
        FlyLayer.Children.Add(image);

        const double ms = 520;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        image.BeginAnimation(Canvas.LeftProperty, Anim.To(end.X, ms, ease));
        image.BeginAnimation(Canvas.TopProperty, Anim.To(end.Y, ms, toTrash ? new BackEase { EasingMode = EasingMode.EaseIn, Amplitude = 0.3 } : ease));
        image.BeginAnimation(WidthProperty, Anim.To(end.Width, ms, ease));
        image.BeginAnimation(HeightProperty, Anim.To(end.Height, ms, ease));
        image.BeginAnimation(Border.CornerRadiusProperty, null);
        ((RotateTransform)image.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, Anim.To(toTrash ? -14 : 0, ms, ease));
        var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(ms) };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.55)));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), Anim.Out));
        fade.Completed += (_, _) =>
        {
            FlyLayer.Children.Remove(image);
            landed?.Invoke();
        };
        image.BeginAnimation(OpacityProperty, fade);
    }
}
