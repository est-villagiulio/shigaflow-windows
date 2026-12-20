using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace Shigaflow;

/// <summary>
/// The per-download progress window (like IDM's "File download" window). It only shows and controls the download;
/// closing it ("Hide") never stops the download.
/// </summary>
public partial class DownloadProgressWindow : Window
{
    private readonly MainWindow _main;
    private readonly DownloadItem _item;
    private bool _dirty;
    private readonly System.Windows.Threading.DispatcherTimer _refreshTimer;
    private bool _detailsHidden = true; // the per-connection list is collapsed until "Show details" is clicked

    /// <summary>Set when the window is closed by Cancel: the download was paused on purpose, so it does not go to the tray stack.</summary>
    public bool SkipTray { get; private set; }
    private bool _ready;
    private bool _syncing;
    private bool _optionTab;

    public DownloadProgressWindow(MainWindow main, DownloadItem item)
    {
        InitializeComponent();
        _main = main;
        _item = item;
        DataContext = item;
        item.PropertyChanged += Item_PropertyChanged;
        // Refresh a few times per second at most: with many downloads the item raises thousands of change notifications
        // per second, and refreshing (and re-titling) the window for each of them made the windows unresponsive.
        _refreshTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _refreshTimer.Tick += (_, _) => { if (_dirty) { _dirty = false; Refresh(); } };
        _refreshTimer.Start();
        Closed += (_, _) => { item.PropertyChanged -= Item_PropertyChanged; _refreshTimer.Stop(); };
        LoadOptions();
        _ready = true;
        ShowTab(false);
        Refresh();
    }

    // The download engine raises property changes from worker threads; just note it, the timer refreshes on the UI thread.
    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e) => _dirty = true;

    private void Refresh()
    {
        bool done = _item.IsComplete;
        PathText.Text = string.IsNullOrWhiteSpace(_item.DestinationPath) ? "" : "Save to: " + _item.DestinationPath;
        HeadlineText.Text = done ? "Download complete" : _item.Status switch
        {
            "Rebuilding" => "Rebuilding the file",
            "Paused" => "Paused",
            "Cancelled" => "Cancelled",
            "Failed" => "Failed",
            "Queued" or "Checking" => "Starting",
            _ => "Downloading"
        };
        string title = done ? $"Complete — {_item.Name}" : _item.Status == "Rebuilding" ? $"Rebuilding {_item.Progress:0}% — {_item.Name}" : $"{_item.Progress:0}% — {_item.Name}";
        if (Title != title) Title = title; // changing the caption repaints the title bar: only when the text really changed

        ActivePanel.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        DonePanel.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.Content = _item.PauseResumeText;
        bool rebuilding = _item.Status == "Rebuilding";
        PauseButton.IsEnabled = !rebuilding && !(_item.IsRecording && !_item.IsBusy);
        CancelButton.IsEnabled = !rebuilding; // Cancel now also just closes the window of a download that is not running

        bool hasParts = _item.Segments.Count > 1;
        DetailsButton.Visibility = hasParts && !_optionTab ? Visibility.Visible : Visibility.Collapsed;
        PartsPanel.Visibility = hasParts && !_detailsHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- tabs

    private void ShowTab(bool option)
    {
        _optionTab = option;
        StatusTab.Visibility = option ? Visibility.Collapsed : Visibility.Visible;
        OptionTab.Visibility = option ? Visibility.Visible : Visibility.Collapsed;
        StyleTab(StatusTabButton, !option);
        StyleTab(OptionTabButton, option);
        if (_ready) Refresh();
    }

    private void StyleTab(System.Windows.Controls.Button button, bool active)
    {
        button.Background = (System.Windows.Media.Brush)FindResource(active ? "AccentBrush" : "PanelAltBrush");
        button.Foreground = (System.Windows.Media.Brush)FindResource(active ? "AccentTextBrush" : "TextBrush");
        button.BorderBrush = (System.Windows.Media.Brush)FindResource(active ? "AccentBrush" : "StrokeBrush");
    }

    private void StatusTab_Click(object sender, RoutedEventArgs e) => ShowTab(false);
    private void OptionTab_Click(object sender, RoutedEventArgs e) => ShowTab(true);

    // ---------------------------------------------------------------- options (applied immediately, nothing to save)

    private void LoadOptions()
    {
        _syncing = true;
        double limit = _item.SpeedLimitBytesPerSecond;
        if (limit > 0)
        {
            bool mb = limit >= 1024 * 1024 && Math.Abs(limit % (1024 * 1024)) < 1;
            LimitUnit.SelectedIndex = mb ? 1 : 0;
            LimitBox.Text = (limit / (mb ? 1024d * 1024d : 1024d)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            LimitCheck.IsChecked = true;
            LimitRow.IsEnabled = true;
        }
        ActionNone.IsChecked = _item.CompleteAction is not ("openFile" or "openFolder" or "closeWindow");
        ActionOpenFile.IsChecked = _item.CompleteAction == "openFile";
        ActionOpenFolder.IsChecked = _item.CompleteAction == "openFolder";
        ActionCloseWindow.IsChecked = _item.CompleteAction == "closeWindow";
        LimitNote.Visibility = _item.IsStream ? Visibility.Visible : Visibility.Collapsed;
        _syncing = false;
    }

    private void ApplyLimit()
    {
        if (!_ready || _syncing) return;
        LimitRow.IsEnabled = LimitCheck.IsChecked == true;
        double bytes = 0;
        if (LimitCheck.IsChecked == true &&
            double.TryParse(LimitBox.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double value) && value > 0)
        {
            bool mb = LimitUnit.SelectedIndex == 1;
            bytes = Math.Max(1024, value * (mb ? 1024d * 1024d : 1024d));
        }
        _item.SetSpeedLimit(bytes);
    }

    private void Limit_Changed(object sender, RoutedEventArgs e) => ApplyLimit();
    private void LimitBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyLimit();
    private void LimitUnit_Changed(object sender, SelectionChangedEventArgs e) => ApplyLimit();

    // The four "when complete" boxes behave like radio buttons: checking one unchecks the others.
    private void Action_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncing || sender is not System.Windows.Controls.CheckBox box) return;
        _syncing = true;
        foreach (var other in new[] { ActionNone, ActionOpenFile, ActionOpenFolder, ActionCloseWindow })
            if (!ReferenceEquals(other, box)) other.IsChecked = false;
        _syncing = false;
        _item.CompleteAction = box.Tag as string ?? "none";
    }

    private void Action_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncing) return;
        if (new[] { ActionNone, ActionOpenFile, ActionOpenFolder, ActionCloseWindow }.Any(b => b.IsChecked == true)) return;
        // Unchecking the active choice falls back to "Do nothing".
        _syncing = true;
        ActionNone.IsChecked = true;
        _syncing = false;
        _item.CompleteAction = "none";
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        _detailsHidden = !_detailsHidden;
        DetailsButton.Content = _detailsHidden ? "Show details" : "Hide details";
        Refresh();
    }

    private void Pause_Click(object sender, RoutedEventArgs e) => _main.ProgressWindowTogglePause(_item);
    // Cancel: pause the download (when it is still running) and close the window. The download stays in the list, paused.
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _main.ProgressWindowPause(_item);
        SkipTray = true;
        Close();
    }

    // Finished download: opening the file or its folder also closes the window.
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        _main.ProgressWindowOpenFile(_item);
        Close();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        _main.ProgressWindowOpenFolder(_item);
        Close();
    }
}
