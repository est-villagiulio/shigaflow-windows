using System.Windows;
using System.Windows.Controls;

namespace Shigaflow;

// Per-download progress windows, the "mini window" (like IDM's "File download" window). File downloads only.
//  - One opens automatically for every new file download (setting ShowProgressWindowOnNewDownload).
//  - While a download is in progress its window can be reopened (double-click the row, or "Progress Window" in
//    the row menu). Once a download is complete its window can no longer be opened.
//  - Closing a window ("Hide") never stops the download.
public partial class MainWindow
{
    private readonly Dictionary<object, Window> _progressWindows = new();
    private bool _progressWindowsHooked;
    private int _progressWindowCascade;
    private long _lastSortRefreshTick; // re-sorting the list on every progress report is expensive: at most once a second

    private void HookProgressWindows()
    {
        if (_progressWindowsHooked) return;
        _progressWindowsHooked = true;
        // A removed download takes its window with it; closing Shigaflow closes every progress window
        // (otherwise an open one would keep the application running).
        _items.CollectionChanged += (_, _) => CloseProgressWindowsOfRemovedItems();
        Closed += (_, _) =>
        {
            _closingProgressWindows = true;
            _trayStackWindow?.Close();
            foreach (var window in _progressWindows.Values.ToList()) window.Close();
        };
    }

    private void CloseProgressWindowsOfRemovedItems()
    {
        foreach (var pair in _progressWindows.ToList())
        {
            if (pair.Key is DownloadItem download && !_items.Contains(download)) pair.Value.Close();
        }
    }

    private void PlaceProgressWindow(Window window)
    {
        // Cascade a little so several windows do not sit exactly on top of each other.
        var area = SystemParameters.WorkArea;
        window.MaxHeight = area.Height - 16; // a taller window scrolls instead of leaving the screen
        window.Loaded += (_, _) => WindowFit.KeepInside(window);
        double offset = (_progressWindowCascade++ % 8) * 28;
        window.Left = Math.Max(area.Left, area.Left + (area.Width - window.Width) / 2 + offset - 100);
        window.Top = Math.Max(area.Top, area.Top + (area.Height - 460) / 2 + offset - 60);
    }

    private void ShowOrActivate(object key, Func<Window> create)
    {
        HookProgressWindows();
        if (_progressWindows.TryGetValue(key, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = create();
        PlaceProgressWindow(window);
        _progressWindows[key] = window;
        RemoveFromTrayStack(key); // the window is back, so it no longer sits in the tray
        window.Closed += (_, _) =>
        {
            _progressWindows.Remove(key);
            // Closing (X) the window of a download that is still running hides it in the tray stack; Cancel does not.
            if (window is DownloadProgressWindow { SkipTray: true }) return;
            MoveToTrayIfRunning(key);
        };
        window.Show();
    }

    /// <summary>Opens (or brings forward) the progress window of a download that is not finished yet.</summary>
    internal void ShowDownloadProgressWindow(DownloadItem item)
    {
        if (item.IsComplete || !_items.Contains(item)) return; // a finished download has no progress window
        ShowOrActivate(item, () => new DownloadProgressWindow(this, item));
    }

    private void AutoShowProgressWindow(DownloadItem item)
    {
        if (_settings.ShowProgressWindowOnNewDownload) ShowDownloadProgressWindow(item);
    }

    // Double-click a row of a download that is still in progress.
    private void DownloadsList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (RowItemUnderMouse(e) is DownloadItem item) ShowDownloadProgressWindow(item);
    }

    private static object? RowItemUnderMouse(System.Windows.Input.MouseButtonEventArgs e)
    {
        for (DependencyObject? d = e.OriginalSource as DependencyObject; d != null; d = ParentOf(d))
        {
            if (d is System.Windows.Controls.Primitives.DataGridColumnHeader) return null;
            if (d is System.Windows.Controls.Primitives.ScrollBar) return null;
            if (d is DataGridRow row) return row.Item;
        }
        return null;
    }

    // ----- commands used by the progress windows: the same handlers the list uses, so behaviour is identical -----

    private static FrameworkElement Tagged(object item) => new FrameworkElement { Tag = item };

    internal void ProgressWindowTogglePause(DownloadItem item) => TogglePauseResumeItem_Click(Tagged(item), new RoutedEventArgs());
    // Pause a download that is running (used by the mini window's Cancel); anything else is left as it is.
    internal void ProgressWindowPause(DownloadItem item)
    {
        if (!item.IsBusy || item.Status is "Paused" or "Cancelled" or "Failed" or "Complete" or "Cancelling" or "Rebuilding") return;
        PauseItem(item);
    }

    internal void ProgressWindowCancel(DownloadItem item) => CancelItem_Click(Tagged(item), new RoutedEventArgs());
    internal void ProgressWindowOpenFile(DownloadItem item) => OpenFileItem_Click(Tagged(item), new RoutedEventArgs());
    internal void ProgressWindowOpenFolder(DownloadItem item) => OpenFileLocationItem_Click(Tagged(item), new RoutedEventArgs());

}
