using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Shigaflow;

// 1. When a mini window is hidden while its download is still running, the download goes onto a stack that is shown
//    from the system tray icon (one flyout, all hidden downloads stacked together). File downloads only.
// 2. "When the download is complete" choices made in the mini window's Option tab are carried out here, so they work
//    whether the mini window is open, hidden or never opened.
public partial class MainWindow
{
    private readonly ObservableCollection<DownloadItem> _trayStack = new();
    private TrayStackWindow? _trayStackWindow;
    private DispatcherTimer? _trayStackTimer;
    private bool _closingProgressWindows;

    // ----------------------------------------------------------------- tray stack

    // Is this item still running (so that hiding its window should park it in the tray)?
    private bool IsActiveForTray(DownloadItem item) => _items.Contains(item) && !item.IsComplete && item.IsBusy;

    private void MoveToTrayIfRunning(object key)
    {
        if (key is not DownloadItem item) return;
        if (_closingProgressWindows || !IsActiveForTray(item) || _trayStack.Contains(item)) return;
        _trayStack.Add(item);
        EnsureTrayStackTimer();
        UpdateTrayTooltip();
        ShowTrayStackWindow(); // shows where the window went
    }

    private void RemoveFromTrayStack(object key)
    {
        if (key is not DownloadItem item || !_trayStack.Remove(item)) return;
        UpdateTrayTooltip();
        if (_trayStack.Count == 0) StopTrayStackTimer();
    }

    internal void ShowTrayStackWindow()
    {
        if (_trayStack.Count == 0 || _closingProgressWindows) return;
        if (_trayStackWindow != null) { _trayStackWindow.Activate(); return; }
        _trayStackWindow = new TrayStackWindow(this, _trayStack);
        _trayStackWindow.Closed += (_, _) => _trayStackWindow = null;
        _trayStackWindow.Show();
        _trayStackWindow.Activate();
    }

    internal void ShowMainWindowFromTray() => RestoreFromTray();

    // "Show" on a stacked card: the mini window comes back and the item leaves the stack.
    internal void ShowFromTrayStack(object? item)
    {
        if (item is DownloadItem d) ShowDownloadProgressWindow(d);
    }

    internal void TrayStackTogglePause(object? item)
    {
        if (item is DownloadItem d) ProgressWindowTogglePause(d);
    }

    private void EnsureTrayStackTimer()
    {
        if (_trayStackTimer != null) return;
        _trayStackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _trayStackTimer.Tick += (_, _) => PruneTrayStack();
        _trayStackTimer.Start();
    }

    private void StopTrayStackTimer()
    {
        _trayStackTimer?.Stop();
        _trayStackTimer = null;
        UpdateTrayTooltip();
    }

    // Finished, failed, cancelled or removed items leave the stack; the tray tooltip follows the progress.
    private void PruneTrayStack()
    {
        foreach (var item in _trayStack.ToList())
            if (!IsActiveForTray(item)) _trayStack.Remove(item);
        if (_trayStack.Count == 0) StopTrayStackTimer();
        else UpdateTrayTooltip();
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon == null) return;
        string text = "Shigaflow";
        if (_trayStack.Count > 0)
        {
            if (_trayStack.Count == 1)
            {
                string name = _trayStack[0].Name;
                string shortName = name.Length > 36 ? name[..36] + "…" : name;
                text = $"{shortName} — {_trayStack[0].Progress:0}%";
            }
            else
            {
                double average = _trayStack.Average(d => d.Progress);
                text = $"Shigaflow — {_trayStack.Count} downloads · {average:0}%";
            }
        }
        // NotifyIcon.Text accepts at most 63 characters.
        _trayIcon.Text = text.Length > 63 ? text[..62] + "…" : text;
    }

    // ----------------------------------------------------------------- "when complete" choices

    private void HookCompletionTracking()
    {
        foreach (var download in _items)
        {
            download.CompletionHandled = download.IsComplete;
            download.PropertyChanged += DownloadCompletion_PropertyChanged;
        }
        _items.CollectionChanged += (_, e) =>
        {
            if (e.NewItems == null) return;
            foreach (DownloadItem download in e.NewItems)
            {
                download.CompletionHandled = download.IsComplete;
                download.PropertyChanged += DownloadCompletion_PropertyChanged;
            }
        };
    }

    private void DownloadCompletion_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not DownloadItem item) return;
        if (e.PropertyName is not (nameof(DownloadItem.Status) or nameof(DownloadItem.IsComplete))) return;
        if (!item.IsComplete) { item.CompletionHandled = false; return; } // started again: it can complete again
        if (item.CompletionHandled) return;
        item.CompletionHandled = true;
        Dispatcher.BeginInvoke(new Action(() => OnDownloadCompleted(item)));
    }

    private void OnDownloadCompleted(DownloadItem item)
    {
        bool wasInTray = _trayStack.Contains(item);
        RemoveFromTrayStack(item);

        switch (item.CompleteAction)
        {
            case "openFile": ProgressWindowOpenFile(item); break;
            case "openFolder": ProgressWindowOpenFolder(item); break;
            case "closeWindow":
                if (_progressWindows.TryGetValue(item, out var window)) window.Close();
                break;
        }

        // A download that finished while its window was hidden in the tray: say so.
        if (wasInTray && _trayIcon != null)
        {
            _trayIcon.BalloonTipTitle = "Download complete";
            _trayIcon.BalloonTipText = item.Name;
            _trayIcon.ShowBalloonTip(2500);
        }
    }
}
