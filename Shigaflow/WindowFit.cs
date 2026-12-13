using System.Windows;
using System.Windows.Media;

namespace Shigaflow;

/// <summary>
/// Makes windows fit small screens (for example 1366x768, or a bigger screen with 125% / 150% scaling), where the
/// window designed for 1360x800 used to be taller than the visible desktop: its title bar (close / minimize) or its
/// bottom edge ended up outside the screen. Windows are sized to the work area (the screen without the taskbar), the
/// content is scaled down a little when even the minimum size would not fit, and windows are kept inside the screen.
/// </summary>
internal static class WindowFit
{
    private const double Margin = 16;

    private static (double Scale, Rect Area) Measure(double designWidth, double designHeight)
    {
        Rect area = SystemParameters.WorkArea;
        double scale = Math.Min(1.0, Math.Min((area.Width - Margin) / designWidth, (area.Height - Margin) / designHeight));
        return (Math.Max(0.5, scale), area);
    }

    private static void ScaleContent(Window window, double scale)
    {
        if (scale < 1 && window.Content is FrameworkElement root)
            root.LayoutTransform = new ScaleTransform(scale, scale);
    }

    /// <summary>The resizable main window: size to the work area, shrink the content only if the minimum size does not fit.</summary>
    public static void FitMain(Window window)
    {
        var (scale, area) = Measure(window.MinWidth, window.MinHeight);
        ScaleContent(window, scale);
        window.MinWidth = Math.Floor(window.MinWidth * scale);
        window.MinHeight = Math.Floor(window.MinHeight * scale);
        window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, area.Width - Margin));
        window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, area.Height - Margin));
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = area.Left + (area.Width - window.Width) / 2;
        window.Top = area.Top + (area.Height - window.Height) / 2;
    }

    /// <summary>A window with a fixed size (Settings): scale the whole window down when it is taller or wider than the screen.</summary>
    public static void FitFixed(Window window)
    {
        double width = window.Width, height = window.Height;
        var (scale, _) = Measure(width, height);
        if (scale >= 1) return;
        ScaleContent(window, scale);
        window.MinWidth = window.Width = Math.Floor(width * scale);
        window.MinHeight = window.Height = Math.Floor(height * scale);
    }

    /// <summary>Moves a window that sticks out of the work area back inside it (title bar first).</summary>
    public static void KeepInside(Window window)
    {
        Rect area = SystemParameters.WorkArea;
        double width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        double height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        if (double.IsNaN(width) || double.IsNaN(height)) return;
        if (window.Left + width > area.Right) window.Left = area.Right - width;
        if (window.Top + height > area.Bottom) window.Top = area.Bottom - height;
        if (window.Left < area.Left) window.Left = area.Left;
        if (window.Top < area.Top) window.Top = area.Top;
    }
}
