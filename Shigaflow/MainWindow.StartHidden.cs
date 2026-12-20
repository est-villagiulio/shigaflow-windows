namespace Shigaflow;

public partial class MainWindow
{
    // True when Shigaflow was started hidden in the tray (Windows start-up). The window's Loaded event, which normally
    // starts the browser pipe and the torrent engine, does not happen until the window is shown for the first time.
    private bool _startedWhileHidden;

    /// <summary>
    /// Starts Shigaflow with the window never shown: only the tray icon appears. The same start-up work that the
    /// Loaded event does runs right away, so browser captures and torrents work from the first second.
    /// </summary>
    public void StartHiddenInTray()
    {
        _startedWhileHidden = true;
        _ = RunNativePipeServerAsync();
        _ = InitializeTorrentEngineAsync();
    }
}
