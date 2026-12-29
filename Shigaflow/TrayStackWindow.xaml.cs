using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Shigaflow;

/// <summary>
/// The tray flyout: every download whose mini window was closed while it is still running, stacked together.
/// Click a card (or "Show") to bring its mini window back.
/// </summary>
public partial class TrayStackWindow : Window
{
    private readonly MainWindow _main;
    private readonly ObservableCollection<DownloadItem> _stack;
    private readonly DateTime _shownAt = DateTime.UtcNow;

    public TrayStackWindow(MainWindow main, ObservableCollection<DownloadItem> stack)
    {
        InitializeComponent();
        _main = main;
        _stack = stack;
        Stack.ItemsSource = stack;
        stack.CollectionChanged += Stack_CollectionChanged;
        Closed += (_, _) => stack.CollectionChanged -= Stack_CollectionChanged;
        // A click on a card or on its buttons is handled here (the cards are data templates).
        Stack.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(CardButton_Click));
        Stack.PreviewMouseLeftButtonUp += Card_MouseUp;
        Deactivated += (_, _) =>
        {
            // Right after opening, Windows may still be moving focus around (the mini window that just closed).
            if (DateTime.UtcNow - _shownAt < TimeSpan.FromMilliseconds(700))
            {
                Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Activate(); }), System.Windows.Threading.DispatcherPriority.Background);
                return;
            }
            Close();
        };
        SizeChanged += (_, _) => PlaceNearTray();
        UpdateCount();
        PlaceNearTray();
    }

    private void Stack_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateCount();
        if (_stack.Count == 0) Close();
    }

    private void UpdateCount() => CountText.Text = _stack.Count == 1 ? "1 item" : $"{_stack.Count} items";

    // Bottom-right of the work area, just above the taskbar, where the tray icon lives.
    private void PlaceNearTray()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 8;
        Top = area.Bottom - ActualHeight - 8;
    }

    private void CardButton_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not System.Windows.Controls.Button button) return;
        e.Handled = true;
        if (button.Uid == "pause") _main.TrayStackTogglePause(button.Tag);
        else if (button.Uid == "show") { _main.ShowFromTrayStack(button.Tag); Close(); }
    }

    private void Card_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Clicks on the buttons are handled by CardButton_Click; a click anywhere else on the card shows its window.
        for (DependencyObject? d = e.OriginalSource as DependencyObject; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase) return;
            if (d is Border border && border.Tag != null && border.Cursor == System.Windows.Input.Cursors.Hand)
            {
                _main.ShowFromTrayStack(border.Tag);
                Close();
                return;
            }
        }
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e)
    {
        _main.ShowMainWindowFromTray();
        Close();
    }
}
