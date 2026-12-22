using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WMSync.Windows.Controls;

public partial class TabBackdropControl : UserControl
{
    private bool _animationsStarted;

    public TabBackdropControl()
    {
        InitializeComponent();
        Loaded += (_, _) => StartAmbientAnimations();
    }

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Brush MakeRadial(string centerHex, string edgeHex, double cx, double cy, double rx, double ry)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(cx, cy),
            GradientOrigin = new Point(cx, cy),
            RadiusX = rx,
            RadiusY = ry
        };
        brush.GradientStops.Add(new GradientStop(ParseColor(centerHex), 0.0));
        brush.GradientStops.Add(new GradientStop(ParseColor(edgeHex), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush MakeAccent(string c1, string c2, string c3)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0)
        };
        brush.GradientStops.Add(new GradientStop(ParseColor(c1), 0.0));
        brush.GradientStops.Add(new GradientStop(ParseColor(c2), 0.5));
        brush.GradientStops.Add(new GradientStop(ParseColor(c3), 1.0));
        brush.Freeze();
        return brush;
    }

    private void StartAmbientAnimations()
    {
        if (_animationsStarted)
        {
            return;
        }
        _animationsStarted = true;

        // Top-right gentle float + opacity breath
        AttachFloatAndPulse(SyncTopRightShift, SyncTopRightCanvas, -7, 5.5, 0.66, 0.88, 4.2);
        AttachFloatAndPulse(SettingsTopRightShift, SettingsTopRightCanvas, -6, 6.0, 0.64, 0.86, 4.5);
        AttachFloatAndPulse(LogsTopRightShift, LogsTopRightCanvas, -6, 5.8, 0.64, 0.86, 4.4);
        AttachFloatAndPulse(HelpTopRightShift, HelpTopRightCanvas, -5, 6.4, 0.50, 0.66, 4.8);
        AttachFloatAndPulse(ContactTopRightShift, ContactTopRightCanvas, -7, 5.6, 0.66, 0.88, 4.3);

        // Bottom-left counter-phase gentle float + opacity breath
        AttachFloatAndPulse(SyncBottomLeftShift, SyncBottomLeftCanvas, 6, 6.2, 0.60, 0.84, 4.8);
        AttachFloatAndPulse(SettingsBottomLeftShift, SettingsBottomLeftCanvas, 5, 6.6, 0.58, 0.82, 5.1);
        AttachFloatAndPulse(LogsBottomLeftShift, LogsBottomLeftCanvas, 6, 6.4, 0.58, 0.82, 5.0);
        AttachFloatAndPulse(HelpBottomLeftShift, HelpBottomLeftCanvas, 5, 6.8, 0.56, 0.80, 5.2);
        AttachFloatAndPulse(ContactBottomLeftShift, ContactBottomLeftCanvas, 6, 6.1, 0.60, 0.84, 4.7);

        // Gentle sparkle twinkle on Sync & Help
        AttachTwinkle(SyncSparkleGroup, 0.42, 0.96, 2.5);
        AttachTwinkle(HelpSparkleGroup, 0.45, 0.96, 2.7);
    }

    private static void AttachFloatAndPulse(
        TranslateTransform transform,
        UIElement target,
        double toY,
        double floatSeconds,
        double minOpacity,
        double maxOpacity,
        double pulseSeconds)
    {
        var floatAnim = new DoubleAnimation
        {
            From = 0,
            To = toY,
            Duration = TimeSpan.FromSeconds(floatSeconds),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        transform.BeginAnimation(TranslateTransform.YProperty, floatAnim);

        var pulseAnim = new DoubleAnimation
        {
            From = minOpacity,
            To = maxOpacity,
            Duration = TimeSpan.FromSeconds(pulseSeconds),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        target.BeginAnimation(OpacityProperty, pulseAnim);
    }

    private static void AttachTwinkle(UIElement target, double minOpacity, double maxOpacity, double seconds)
    {
        var twinkle = new DoubleAnimation
        {
            From = minOpacity,
            To = maxOpacity,
            Duration = TimeSpan.FromSeconds(seconds),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        target.BeginAnimation(OpacityProperty, twinkle);
    }

    public void SetActiveTab(int index)
    {
        string baseHex;
        Brush topGlow;
        Brush bottomGlow;
        Brush centerGlow;
        Brush accent;

        switch (index)
        {
            case 0: // Ender Chest
                baseHex = "#081518";
                topGlow = MakeRadial("#7014B8A6", "#0014B8A6", 0.88, 0.08, 0.65, 0.58);
                bottomGlow = MakeRadial("#5C8B5CF6", "#008B5CF6", 0.10, 0.96, 0.62, 0.56);
                centerGlow = MakeRadial("#2410B981", "#0010B981", 0.50, 0.45, 0.45, 0.38);
                accent = MakeAccent("#2DD4BF", "#10B981", "#A78BFA");
                break;
            case 1: // Command Block
                baseHex = "#16100D";
                topGlow = MakeRadial("#73D68854", "#00D68854", 0.88, 0.08, 0.65, 0.58);
                bottomGlow = MakeRadial("#3D94A3B8", "#0094A3B8", 0.10, 0.96, 0.60, 0.54);
                centerGlow = MakeRadial("#29B8744A", "#00B8744A", 0.55, 0.50, 0.45, 0.36);
                accent = MakeAccent("#E2AC84", "#CE936A", "#94A3B8");
                break;
            case 2: // Explorer Map
                baseHex = "#13140E";
                topGlow = MakeRadial("#66DEC180", "#00DEC180", 0.88, 0.08, 0.65, 0.58);
                bottomGlow = MakeRadial("#4722C55E", "#0022C55E", 0.10, 0.96, 0.60, 0.54);
                centerGlow = MakeRadial("#2438BDF8", "#0038BDF8", 0.50, 0.45, 0.45, 0.38);
                accent = MakeAccent("#EFE1C2", "#4ADE80", "#38BDF8");
                break;
            case 3: // Minecraft Book
                baseHex = "#15100C";
                topGlow = MakeRadial("#6BC27638", "#00C27638", 0.88, 0.08, 0.65, 0.58);
                bottomGlow = MakeRadial("#4D10B981", "#0010B981", 0.10, 0.96, 0.60, 0.54);
                centerGlow = MakeRadial("#1AF5ECD7", "#00F5ECD7", 0.52, 0.48, 0.45, 0.38);
                accent = MakeAccent("#C8844A", "#F5ECD7", "#10B981");
                break;
            default: // Iron Compass
                baseHex = "#111118";
                topGlow = MakeRadial("#61EF4444", "#00EF4444", 0.88, 0.08, 0.65, 0.58);
                bottomGlow = MakeRadial("#4D94A3B8", "#0094A3B8", 0.10, 0.96, 0.62, 0.56);
                centerGlow = MakeRadial("#1CCBD5E1", "#00CBD5E1", 0.50, 0.45, 0.45, 0.38);
                accent = MakeAccent("#F87171", "#CBD5E1", "#64748B");
                break;
        }

        BaseCanvasRect.Fill = new SolidColorBrush(ParseColor(baseHex));
        TopRightGlowRect.Fill = topGlow;
        BottomLeftGlowRect.Fill = bottomGlow;
        CenterGlowRect.Fill = centerGlow;
        TopAccentBar.Background = accent;

        var layers = new[] { BackdropSync, BackdropSettings, BackdropLogs, BackdropHelp, BackdropContact };
        for (var i = 0; i < layers.Length; i++)
        {
            if (i == index)
            {
                layers[i].Visibility = Visibility.Visible;
                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                layers[i].BeginAnimation(OpacityProperty, fade);
            }
            else
            {
                layers[i].Visibility = Visibility.Collapsed;
            }
        }
    }
}
