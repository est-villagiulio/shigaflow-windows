using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Shigaflow;

// Multiple selection in the Downloads and Torrents tables (Ctrl+click, Shift+click, Ctrl+A) and the
// context menus that appear when more than one row is selected.
public partial class MainWindow
{
    private const int ConfirmOpenAtOnce = 10;

    private void DownloadsList_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        HandleGridRightClick(DownloadsList, e);

    private void TorrentsList_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        HandleGridRightClick(TorrentsList, e);

    // Right-click on a row that is already part of the selection keeps the whole selection (so the multi-row menu
    // opens); right-click on any other row selects just that row. Ctrl/Shift + right-click extends the selection.
    private void HandleGridRightClick(DataGrid grid, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        DataGridRow? row = null;
        for (DependencyObject? d = source; d != null; d = ParentOf(d))
        {
            if (d is System.Windows.Controls.Primitives.DataGridColumnHeader) return;
            if (d is DataGridRow r) { row = r; break; }
        }
        if (row == null) return;

        var modifiers = System.Windows.Input.Keyboard.Modifiers;
        bool shift = (modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
        bool ctrl = (modifiers & System.Windows.Input.ModifierKeys.Control) != 0;

        if (shift)
        {
            int anchor = grid.SelectedItems.Count > 0 ? grid.Items.IndexOf(grid.SelectedItems[0]) : -1;
            int target = grid.Items.IndexOf(row.Item);
            if (anchor >= 0 && target >= 0)
            {
                if (!ctrl) grid.SelectedItems.Clear();
                for (int i = Math.Min(anchor, target); i <= Math.Max(anchor, target); i++)
                {
                    object candidate = grid.Items[i];
                    if (!grid.SelectedItems.Contains(candidate)) grid.SelectedItems.Add(candidate);
                }
                return;
            }
        }

        if (ctrl)
        {
            if (!row.IsSelected) row.IsSelected = true;
            return;
        }

        if (!row.IsSelected)
        {
            grid.SelectedItems.Clear();
            row.IsSelected = true;
        }
    }

    private bool ConfirmOpenMany(int count, string what) =>
        count <= ConfirmOpenAtOnce ||
        MessageBox.Show(this, $"Open {count} {what} at once?", "Open selected", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    // =====================================================================================
    // Downloads: menu for several selected rows
    // =====================================================================================

    private void BuildMultiDownloadMenu(ContextMenu menu, List<DownloadItem> selected)
    {
        menu.Items.Clear();

        bool IsRunning(DownloadItem i) => i.IsBusy && i.Status is not ("Complete" or "Cancelled" or "Failed" or "Paused" or "Cancelling");
        bool IsResumable(DownloadItem i) => i.Status is ("Paused" or "Cancelled" or "Failed");

        bool anyRunning = selected.Any(IsRunning);
        bool anyResumable = selected.Any(IsResumable);

        // Resume / Pause: acts only on unfinished downloads; disabled when everything selected is already done.
        string glyph = anyRunning || !anyResumable ? "\uE769" : "\uE768";
        string label = anyRunning || !anyResumable ? "Pause" : "Resume";
        var pauseResume = CreateIconMenuItem(glyph, label, selected, (_, _) =>
        {
            foreach (var item in selected.ToList())
            {
                if (anyRunning) { if (IsRunning(item)) PauseItem(item); }
                else if (IsResumable(item)) ResumeItem(item);
            }
        });
        pauseResume.IsEnabled = anyRunning || anyResumable;
        menu.Items.Add(pauseResume);
        menu.Items.Add(new Separator());

        // Cancel: only downloads still in progress; finished ones are left alone.
        var cancel = CreateIconMenuItem("\uE711", "Cancel", selected, (_, _) =>
        {
            foreach (var item in selected.ToList())
                if (item.IsBusy) CancelItem(item);
        });
        cancel.IsEnabled = selected.Any(i => i.IsBusy);
        menu.Items.Add(cancel);

        menu.Items.Add(CreateIconMenuItem("\uE74D", "Remove", selected, async (_, _) => await RemoveDownloadsAsync(selected.ToList())));
        menu.Items.Add(new Separator());

        var openFile = CreateIconMenuItem("\uE8A5", "Open File", selected, (_, _) => OpenDownloadFiles(selected.ToList()));
        openFile.IsEnabled = selected.Any(i => i.IsComplete);
        menu.Items.Add(openFile);
        menu.Items.Add(CreateIconMenuItem("\uE838", "Open File Location", selected, (_, _) => OpenDownloadLocations(selected.ToList())));
    }

    private async Task RemoveDownloadsAsync(List<DownloadItem> items)
    {
        if (items.Count == 0) return;
        var choice = MessageBox.Show(this,
            $"How would you like to remove these {items.Count} downloads?\n\n" +
            "Yes = Remove them from the list and delete the downloaded files.\n" +
            "No = Remove them from the list but keep the downloaded files.\n" +
            "Cancel = Keep everything.",
            "Remove Downloads", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) return;

        var undeletable = new List<string>();
        foreach (var item in items)
        {
            if (item.IsBusy)
            {
                item.PauseRequested = false;
                lock (item.Gate)
                {
                    item.ResumeSignal?.TrySetResult();
                    item.ResumeSignal = null;
                }
                item.Cts?.Cancel();
                item.Status = "Cancelling";
                item.Detail = "Stopping before removal…";
                try { if (item.Worker != null) await item.Worker; } catch { }
            }

            _items.Remove(item);

            if (choice == MessageBoxResult.Yes)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(item.DestinationPath) && File.Exists(item.DestinationPath))
                        File.Delete(item.DestinationPath);
                }
                catch { undeletable.Add(item.Name); }
            }
            CleanupPartsFolder(item);
        }
        UpdateSummary();

        if (undeletable.Count > 0)
            MessageBox.Show(this,
                "The downloads were removed from the list, but these files could not be deleted:\n\n" + string.Join("\n", undeletable.Take(10)),
                "Some files could not be deleted", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OpenDownloadFiles(List<DownloadItem> items)
    {
        var paths = items.Where(i => i.IsComplete && !string.IsNullOrWhiteSpace(i.DestinationPath))
            .Select(i => i.DestinationPath).ToList();
        if (paths.Count == 0)
        {
            MessageBox.Show(this, "None of the selected downloads has finished yet.", "Open File", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!ConfirmOpenMany(paths.Count, "files")) return;

        var problems = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                if (!File.Exists(path)) { problems.Add(Path.GetFileName(path) + " (file not found)"); continue; }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = Path.GetFullPath(path), UseShellExecute = true });
            }
            catch (Exception ex) { problems.Add(Path.GetFileName(path) + " (" + ex.Message + ")"); }
        }
        if (problems.Count > 0)
            MessageBox.Show(this, "Some files could not be opened:\n\n" + string.Join("\n", problems.Take(10)),
                "Open File", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OpenDownloadLocations(List<DownloadItem> items)
    {
        var fullPaths = new List<string>();
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.DestinationPath)) continue;
            try { fullPaths.Add(Path.GetFullPath(item.DestinationPath)); } catch { }
        }
        var folders = fullPaths.GroupBy(p => Path.GetDirectoryName(p) ?? "", StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0).ToList();
        if (folders.Count == 0)
        {
            MessageBox.Show(this, "The selected downloads do not have a saved file location yet.", "File location unavailable",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!ConfirmOpenMany(folders.Count, "folders")) return;

        var missing = new List<string>();
        foreach (var group in folders)
        {
            string folder = group.Key;
            if (!Directory.Exists(folder)) { missing.Add(folder); continue; }
            try
            {
                var existing = group.Where(p => File.Exists(p)).ToList();
                // One Explorer window per folder; a single file in that folder is highlighted.
                string arguments = existing.Count == 1 ? $"/select,\"{existing[0]}\"" : $"\"{folder}\"";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = "explorer.exe", Arguments = arguments, UseShellExecute = true });
            }
            catch (Exception ex) { missing.Add(folder + " (" + ex.Message + ")"); }
        }
        if (missing.Count > 0)
            MessageBox.Show(this, "These folders could not be opened:\n\n" + string.Join("\n", missing.Take(10)),
                "Open File Location", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // =====================================================================================
    // Torrents: menu for several selected rows
    // =====================================================================================

    private static bool IsTorrentPausedLike(TorrentItem t) => t.Status is "Paused" or "Stopped" or "Queued" or "Error";

    private void BuildMultiTorrentMenu(ContextMenu menu, List<TorrentItem> selected)
    {
        menu.Items.Clear();
        bool anyRunning = selected.Any(t => t.Manager != null && !IsTorrentPausedLike(t));

        menu.Items.Add(CreateIconMenuItem(anyRunning ? "\uE769" : "\uE768", anyRunning ? "Pause" : "Resume", selected,
            async (_, _) => await TorrentsPauseResumeAsync(selected.ToList(), !anyRunning)));
        menu.Items.Add(CreateIconMenuItem("\uE71A", "Stop", selected, async (_, _) => await TorrentsStopAsync(selected.ToList())));
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateIconMenuItem("\uE8A5", "Open File", selected, (_, _) => OpenTorrentFiles(selected.ToList())));
        menu.Items.Add(CreateIconMenuItem("\uE8B7", "Open Download Folder", selected, (_, _) => OpenTorrentFolders(selected.ToList())));
        menu.Items.Add(CreateIconMenuItem("\uE74D", "Remove Torrent", selected, async (_, _) => await RemoveTorrentsAsync(selected.ToList())));
    }

    private async Task TorrentsPauseResumeAsync(List<TorrentItem> items, bool resume)
    {
        if (_torrentService == null) return;
        var errors = new List<string>();
        foreach (var item in items)
        {
            try
            {
                if (resume)
                {
                    if (!IsTorrentPausedLike(item)) continue;
                    if (item.Manager == null && !await EnsureTorrentEngineHandleAsync(item)) continue;
                    await _torrentService.ResumeAsync(item.Manager!);
                    item.Status = item.IsComplete ? "Seeding" : "Downloading";
                    item.Detail = item.IsComplete ? "Completed — seeding resumed" : "Connecting to peers…";
                }
                else
                {
                    if (item.Manager == null || IsTorrentPausedLike(item)) continue;
                    await _torrentService.PauseAsync(item.Manager);
                    item.Status = "Paused";
                    item.Detail = "Paused by you — torrent data is preserved";
                    item.DownloadSpeed = item.UploadSpeed = 0;
                }
            }
            catch (Exception ex) { errors.Add(item.Name + ": " + ex.Message); }
        }
        SaveTorrentHistory();
        if (errors.Count > 0)
            MessageBox.Show(this, string.Join("\n", errors.Take(10)), "Torrent control failed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async Task TorrentsStopAsync(List<TorrentItem> items)
    {
        if (_torrentService == null) return;
        var errors = new List<string>();
        foreach (var item in items)
        {
            if (item.Manager == null || item.Status == "Stopped") continue;
            try
            {
                await _torrentService.StopAsync(item.Manager);
                item.Status = "Stopped";
                item.Detail = "Stopped by you — select Resume to start again";
                item.DownloadSpeed = item.UploadSpeed = 0;
            }
            catch (Exception ex) { errors.Add(item.Name + ": " + ex.Message); }
        }
        SaveTorrentHistory();
        if (errors.Count > 0)
            MessageBox.Show(this, string.Join("\n", errors.Take(10)), "Stop torrent failed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OpenTorrentFiles(List<TorrentItem> items)
    {
        if (!ConfirmOpenMany(items.Count, "torrents' files")) return;
        // Same logic (and messages) as the single-torrent Open File command.
        foreach (var item in items)
            TorrentOpenFile_Click(new FrameworkElement { Tag = item }, new RoutedEventArgs());
    }

    private void OpenTorrentFolders(List<TorrentItem> items)
    {
        var folders = items.Where(t => !string.IsNullOrWhiteSpace(t.SavePath))
            .Select(t => t.SavePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!ConfirmOpenMany(folders.Count, "folders")) return;
        var problems = new List<string>();
        foreach (string folder in folders)
        {
            try
            {
                if (Directory.Exists(folder))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
                else problems.Add(folder + " (folder not found)");
            }
            catch (Exception ex) { problems.Add(folder + " (" + ex.Message + ")"); }
        }
        if (problems.Count > 0)
            MessageBox.Show(this, "Some folders could not be opened:\n\n" + string.Join("\n", problems.Take(10)),
                "Open folder failed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async Task RemoveTorrentsAsync(List<TorrentItem> items)
    {
        if (items.Count == 0) return;
        var choice = MessageBox.Show(this,
            $"How would you like to remove these {items.Count} torrents?\n\n" +
            "Yes = Remove them from the list and delete their downloaded file(s).\n" +
            "No = Remove them from the list but keep the downloaded file(s).\n" +
            "Cancel = Keep the torrents and their files.",
            "Remove Torrents", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) return;

        var kept = new List<string>();
        foreach (var item in items)
        {
            if (item.Manager != null && _torrentService != null)
            {
                try { await _torrentService.RemoveAsync(item.Manager); }
                catch (Exception ex) { kept.Add(item.Name + ": " + ex.Message); continue; }
            }
            _torrents.Remove(item);
            if (choice == MessageBoxResult.Yes) TryDeleteTorrentContent(item);
        }

        foreach (var remaining in _torrents)
        {
            remaining.IsSelectionMode = false;
            remaining.IsBulkSelected = false;
        }
        TorrentSelectButton.Content = "Select";
        SaveTorrentHistory();
        UpdateTorrentSummary();

        if (kept.Count > 0)
            MessageBox.Show(this,
                "These torrents could not be detached from the download engine, so they were kept in the list:\n\n" + string.Join("\n", kept.Take(10)),
                "Remove torrent failed", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // True when a torrent that had downloaded data no longer has it in its save folder (deleted or moved).
    private static bool TorrentContentMissing(string? name, string? savePath, bool complete, double progress)
    {
        if (!complete && !(progress > 0)) return false; // nothing was downloaded yet, so nothing can be missing
        string trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0 || trimmed is "Magnet torrent" or "Torrent") return false;
        if (string.IsNullOrWhiteSpace(savePath)) return false;
        try
        {
            if (!Directory.Exists(savePath)) return true;
            string sanitized = string.Concat(trimmed.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            foreach (string candidate in new[] { trimmed, sanitized })
            {
                string full = Path.Combine(savePath, candidate);
                if (File.Exists(full) || Directory.Exists(full)) return false;
            }
            return true;
        }
        catch { return false; }
    }

    // Adds a listed-but-not-loaded torrent to the torrent engine (only when the user resumes it).
    private async Task<bool> EnsureTorrentEngineHandleAsync(TorrentItem item)
    {
        if (item.Manager != null) return true;
        if (_torrentService == null || string.IsNullOrWhiteSpace(item.Source) || string.IsNullOrWhiteSpace(item.SavePath)) return false;

        bool missing = TorrentContentMissing(item.Name, item.SavePath, item.IsComplete, item.Progress);
        if (missing)
        {
            var answer = MessageBox.Show(this,
                $"The downloaded files of '{item.Name}' are no longer in:\n{item.SavePath}\n\n" +
                "They were deleted or moved. Resuming will download the torrent again. Continue?",
                "Torrent files not found", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return false;
        }
        try
        {
            item.Manager = await _torrentService.AddAsync(item.Source, item.SavePath);
            if (missing) { item.IsComplete = false; item.Progress = 0; item.SessionStartProgress = 0; }
            return true;
        }
        catch (Exception ex)
        {
            item.Status = "Error";
            item.Detail = "Could not start torrent: " + ex.Message;
            return false;
        }
    }
}
