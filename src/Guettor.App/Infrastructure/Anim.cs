using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Guettor.App.Infrastructure;

/// <summary>Small animation helpers so code-behind stays readable.</summary>
public static class Anim
{
    public static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    public static readonly IEasingFunction OutStrong = new QuinticEase { EasingMode = EasingMode.EaseOut };
    public static readonly IEasingFunction InOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
    public static readonly IEasingFunction Back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };

    public static AnimationTimeline To(double to, double ms, IEasingFunction? ease = null, double? from = null) =>
        new DoubleAnimation
        {
            To = to,
            From = from,
            Duration = TimeSpan.FromMilliseconds(ms),
            EasingFunction = ease ?? Out,
            FillBehavior = FillBehavior.HoldEnd,
        };

    public static void Fade(UIElement e, double to, double ms = 200, Action? done = null)
    {
        var a = To(to, ms);
        if (done is not null)
        {
            a.Completed += (_, _) => done();
        }

        e.BeginAnimation(UIElement.OpacityProperty, a);
    }

    public static TranslateTransform Translate(UIElement e)
    {
        if (e.RenderTransform is TranslateTransform t)
        {
            return t;
        }

        if (e.RenderTransform is TransformGroup g && g.Children.OfType<TranslateTransform>().FirstOrDefault() is { } inGroup)
        {
            return inGroup;
        }

        var created = new TranslateTransform();
        e.RenderTransform = created;
        return created;
    }

    public static ScaleTransform Scale(UIElement e)
    {
        if (e.RenderTransform is ScaleTransform s)
        {
            return s;
        }

        if (e.RenderTransform is TransformGroup g && g.Children.OfType<ScaleTransform>().FirstOrDefault() is { } inGroup)
        {
            return inGroup;
        }

        var created = new ScaleTransform(1, 1);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = created;
        return created;
    }

    /// <summary>Fades and slides an element in from <paramref name="dy"/> pixels below.</summary>
    public static void Enter(UIElement e, double dy = 14, double ms = 320, double delayMs = 0)
    {
        e.Opacity = 0;
        var t = Translate(e);
        var fade = To(1, ms, OutStrong, 0);
        var slide = To(0, ms, OutStrong, dy);
        fade.BeginTime = slide.BeginTime = TimeSpan.FromMilliseconds(delayMs);
        e.BeginAnimation(UIElement.OpacityProperty, fade);
        t.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    /// <summary>A quick "bump": scales up then settles back.</summary>
    public static void Bump(UIElement e, double scale = 1.18)
    {
        var s = Scale(e);
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(scale, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), Out));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)), Back));
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>Animates a brush colour from <paramref name="flash"/> back to its current value.</summary>
    public static void Flash(Border border, Color flash, double ms = 650)
    {
        if (border.Background is not SolidColorBrush current)
        {
            return;
        }

        var brush = new SolidColorBrush(flash);
        var rest = current.Color;
        border.Background = brush;
        var a = new ColorAnimation(flash, rest, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out };
        a.Completed += (_, _) => border.Background = current;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, a);
    }

    /// <summary>Animates a grid row/column-free element's height between 0 and its natural size.</summary>
    public static void Collapse(FrameworkElement e, bool open, double ms = 260)
    {
        e.Measure(new Size(e.ActualWidth > 0 ? e.ActualWidth : double.PositiveInfinity, double.PositiveInfinity));
        double natural = e.DesiredSize.Height;
        if (open)
        {
            e.Visibility = Visibility.Visible;
            var a = To(natural, ms, OutStrong, e.ActualHeight > 0 && e.IsVisible ? e.ActualHeight : 0);
            a.Completed += (_, _) =>
            {
                e.BeginAnimation(FrameworkElement.HeightProperty, null);
                e.Height = double.NaN;
            };
            e.BeginAnimation(FrameworkElement.HeightProperty, a);
            Fade(e, 1, ms);
        }
        else
        {
            var a = To(0, ms, OutStrong, e.ActualHeight);
            a.Completed += (_, _) =>
            {
                e.Visibility = Visibility.Collapsed;
                e.BeginAnimation(FrameworkElement.HeightProperty, null);
                e.Height = double.NaN;
            };
            e.BeginAnimation(FrameworkElement.HeightProperty, a);
            Fade(e, 0, ms * 0.7);
        }
    }

    /// <summary>Slides a "pill" (the sliding background of a segmented control) under the target element.</summary>
    public static void MovePill(FrameworkElement pill, FrameworkElement target, FrameworkElement container, bool animate = true)
    {
        if (!target.IsLoaded || !container.IsLoaded || target.ActualWidth == 0)
        {
            return;
        }

        var p = target.TranslatePoint(new Point(0, 0), container);
        var t = Translate(pill);
        if (!animate || pill.Width is double.NaN || pill.Opacity == 0)
        {
            t.BeginAnimation(TranslateTransform.XProperty, null);
            pill.BeginAnimation(FrameworkElement.WidthProperty, null);
            t.X = p.X;
            pill.Width = target.ActualWidth;
            pill.Opacity = 1;
            return;
        }

        t.BeginAnimation(TranslateTransform.XProperty, To(p.X, 320, OutStrong));
        pill.BeginAnimation(FrameworkElement.WidthProperty, To(target.ActualWidth, 320, OutStrong));
    }
}

/// <summary>A border whose content is clipped to its rounded corners (Border alone does not clip).</summary>
public sealed class ClipBorder : Border
{
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        double r = CornerRadius.TopLeft;
        Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), r, r);
    }
}
