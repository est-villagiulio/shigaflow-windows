using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Shigaflow;

// Audio from the browser's bottom-centre audio button:
//  - tracks the visitor played on a page (one Save As for a single track, one folder dialog for several)
//  - live radio recording (Save As first, then the stream is written to the file until stopped)
public partial class MainWindow
{
    private readonly SemaphoreSlim _audioDownloadGate = new(3, 3);
    private readonly Dictionary<string, DownloadItem> _recordingsById = new();
    private readonly HashSet<string> _stoppedBeforeStart = new();

    private static bool IsHttpAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string FormatElapsed(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";

    // =====================================================================================
    // Tracks played on a page
    // =====================================================================================

    private static string AudioBaseName(AudioTrackRequest track, int index)
    {
        string title = (track.Title ?? "").Trim();
        string artist = (track.Artist ?? "").Trim();
        string name = title.Length == 0 ? $"Track {index}"
            : artist.Length > 0 && !title.StartsWith(artist, StringComparison.OrdinalIgnoreCase) ? $"{artist} - {title}"
            : title;
        name = SanitizeFileName(name);
        if (name.Length > 150) name = name[..150];
        name = name.TrimEnd('.', ' ');
        return name.Length == 0 || name == "download.bin" ? $"Track {index}" : name;
    }

    private static string UniqueAudioBase(string folder, string baseName, HashSet<string> used)
    {
        for (int n = 0; ; n++)
        {
            string candidate = n == 0 ? baseName : $"{baseName} ({n})";
            if (used.Contains(candidate)) continue;
            bool taken = false;
            try
            {
                taken = Directory.EnumerateFiles(folder, candidate + ".*")
                    .Any(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            if (taken) continue;
            used.Add(candidate);
            return candidate;
        }
    }

    private async Task AddAudioBatchAsync(BrowserDownloadRequest request)
    {
        var tracks = (request.Tracks ?? new List<AudioTrackRequest>())
            .Where(t => t.Urls != null && t.Urls.Any(IsHttpAddress)).Take(200).ToList();
        if (tracks.Count == 0) return;

        string quality = request.Format switch { "m4a" => "audio-m4a", "original" => "audio-original", _ => "audio-mp3" };
        string extension = StreamEngine.ExtensionFor(quality);
        bool needDeno = tracks.Any(t => t.Urls!.Any(StreamEngine.IsYouTubeUrl));

        // Where to save is asked once, before anything else.
        string folder;
        string? singleBase = null;
        if (tracks.Count == 1)
        {
            string label = quality == "audio-mp3" ? "MP3 audio" : quality == "audio-m4a" ? "M4A audio" : "Audio";
            var saveDialog = new SaveFileDialog
            {
                Title = "Save audio",
                FileName = AudioBaseName(tracks[0], 1) + "." + extension,
                Filter = $"{label} (*.{extension})|*.{extension}|All files (*.*)|*.*",
                AddExtension = false,
                OverwritePrompt = false
            };
            if (saveDialog.ShowDialog(this) != true) return;
            string chosen = Path.GetFullPath(saveDialog.FileName);
            folder = Path.GetDirectoryName(chosen) ?? "";
            singleBase = Path.GetFileNameWithoutExtension(chosen);
        }
        else
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog { Title = $"Choose a folder for {tracks.Count} tracks" };
            if (folderDialog.ShowDialog(this) != true) return;
            folder = folderDialog.FolderName;
        }

        try { Directory.CreateDirectory(folder); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Shigaflow cannot use that folder:\n\n" + ex.Message, "Save audio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(DownloadItem Item, List<string> Urls)>();
        for (int i = 0; i < tracks.Count; i++)
        {
            string baseName = UniqueAudioBase(folder, singleBase ?? AudioBaseName(tracks[i], i + 1), used);
            string path = Path.Combine(folder, baseName + "." + extension);
            var urls = tracks[i].Urls!.Where(IsHttpAddress).Distinct().Take(4).ToList();
            var item = new DownloadItem(Path.GetFileName(path), urls[0])
            {
                IsStream = true,
                StreamQuality = quality,
                Status = "Queued",
                Detail = "Waiting to start…",
                Resume = "Yes",
                IsBusy = true,
                Cts = new CancellationTokenSource(),
                Referer = request.Referer,
                DestinationPath = path
            };
            item.IsSelectionMode = _items.Any(existing => existing.IsSelectionMode);
            entries.Add((item, urls));
        }
        // Newest first in the list, tracks in the order they were played.
        for (int i = entries.Count - 1; i >= 0; i--) _items.Insert(0, entries[i].Item);
        _itemsView.Refresh();
        UpdateSummary();

        StreamTools? tools = null;
        try
        {
            tools = await EnsureStreamToolsAsync(entries[0].Item, needDeno);
            if (tools != null) await StreamEngine.UpdateIfDueAsync(tools, false, entries[0].Item.Cts!.Token);
        }
        catch (OperationCanceledException) { tools = null; }
        catch (Exception ex)
        {
            tools = null;
            MessageBox.Show(this, "Shigaflow could not start the audio download:\n\n" + ex.Message, "Save audio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        if (tools == null)
        {
            foreach (var entry in entries) DiscardStreamPlaceholder(entry.Item);
            return;
        }

        foreach (var entry in entries)
            _ = RunAudioTrackAsync(entry.Item, entry.Urls, tools, request.Referer);
    }

    private void FinishAudioStopped(DownloadItem item)
    {
        item.Status = item.PauseRequested ? "Paused" : "Cancelled";
        item.Speed = "—";
        item.Detail = item.PauseRequested ? "Paused — the partial audio is kept" : "Download cancelled";
        item.IsBusy = false;
        UpdateSummary();
    }

    // At most three tracks download at the same time; the rest wait their turn.
    private async Task RunAudioTrackAsync(DownloadItem item, List<string> urls, StreamTools tools, string? referer)
    {
        CancellationToken ct = item.Cts!.Token;
        try { await _audioDownloadGate.WaitAsync(ct); }
        catch (OperationCanceledException) { FinishAudioStopped(item); return; }

        try
        {
            if (urls.Count > 1)
            {
                // Several candidate addresses: use the first one the video engine can read.
                item.Status = "Checking";
                item.Detail = "Finding the track…";
                var probe = await StreamEngine.ProbeAsync(tools, urls, referer, _settings.StreamCookiesFromBrowser, ct);
                if (probe.Url == null)
                {
                    item.Status = "Failed";
                    item.Speed = "—";
                    item.Detail = string.IsNullOrWhiteSpace(probe.Error) ? "Shigaflow could not read this track." : probe.Error;
                    item.IsBusy = false;
                    UpdateSummary();
                    return;
                }
                item.Url = probe.Url;
            }

            StartStreamDownload(item, tools, "mp4"); // the container argument is ignored for audio
            if (item.Worker != null) await item.Worker;
        }
        catch (OperationCanceledException) { FinishAudioStopped(item); }
        catch (Exception ex)
        {
            item.Status = "Failed";
            item.Speed = "—";
            item.Detail = ex.Message;
            item.IsBusy = false;
            UpdateSummary();
        }
        finally
        {
            _audioDownloadGate.Release();
        }
    }

    // =====================================================================================
    // Live radio recording
    // =====================================================================================

    private void StopRecordingById(string? recordId)
    {
        if (string.IsNullOrEmpty(recordId)) return;
        if (_recordingsById.TryGetValue(recordId, out var item)) StopRecording(item);
        else
        {
            // The page asked to stop while the Save As dialog was still open.
            if (_stoppedBeforeStart.Count > 200) _stoppedBeforeStart.Clear();
            _stoppedBeforeStart.Add(recordId);
        }
    }

    private void StopRecording(DownloadItem item)
    {
        if (!item.IsBusy) return;
        item.Detail = "Stopping…";
        item.Cts?.Cancel();
    }

    private async Task StartRecordingAsync(BrowserDownloadRequest request)
    {
        string recordId = request.RecordId ?? "";
        if (recordId.Length == 0 || !IsHttpAddress(request.Url)) return;

        string station = SanitizeFileName(string.IsNullOrWhiteSpace(request.Title) ? "Radio" : request.Title!.Trim());
        if (station.Length > 80) station = station[..80];
        station = station.TrimEnd('.', ' ');
        if (station.Length == 0 || station == "download.bin") station = "Radio";

        var dialog = new SaveFileDialog
        {
            Title = "Save recording",
            FileName = $"{station} {DateTime.Now:yyyy-MM-dd HH-mm}.mp3",
            Filter = "MP3 audio (*.mp3)|*.mp3|AAC audio (*.aac)|*.aac|Ogg audio (*.ogg)|*.ogg|All files (*.*)|*.*",
            AddExtension = false,
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (_stoppedBeforeStart.Remove(recordId)) return;

        string path = GetUniquePath(Path.GetFullPath(dialog.FileName));
        try { Directory.CreateDirectory(Path.GetDirectoryName(path)!); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Shigaflow cannot use that folder:\n\n" + ex.Message, "Save recording", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var item = new DownloadItem(Path.GetFileName(path), request.Url)
        {
            IsStream = true,
            IsRecording = true,
            Status = "Recording",
            Detail = "Connecting to the station…",
            Resume = "No",
            IsBusy = true,
            Cts = new CancellationTokenSource(),
            Referer = request.Referer,
            DestinationPath = path
        };
        item.IsSelectionMode = _items.Any(existing => existing.IsSelectionMode);
        _items.Insert(0, item);
        _itemsView.Refresh();
        UpdateSummary();

        _recordingsById[recordId] = item;
        item.Worker = RunRecordingAsync(item, recordId);
    }

    private void UpdateRecordingUi(DownloadItem item, DateTime started, long bytes)
    {
        var elapsed = DateTime.UtcNow - started;
        item.DownloadedBytes = bytes;
        item.Detail = $"Recording {FormatElapsed(elapsed)} · {FormatBytes(bytes)}";
        item.Speed = elapsed.TotalSeconds > 1 ? DownloadService.FormatSpeed(bytes / elapsed.TotalSeconds) : "—";
    }

    private async Task RunRecordingAsync(DownloadItem item, string recordId)
    {
        var started = DateTime.UtcNow;
        CancellationToken ct = item.Cts!.Token;
        string path = item.DestinationPath;
        try
        {
            (string Path, long Bytes) result;
            if (item.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
                result = await RecordHlsAsync(item, started, ct);
            else
            {
                result = await RecordDirectAsync(item, started, ct);
                if (result.Bytes < 0) result = await RecordHlsAsync(item, started, ct); // the address turned out to be a playlist
            }
            path = result.Path;

            if (result.Bytes <= 0)
            {
                TryDelete(path);
                // Stop pressed before any audio arrived: not an error.
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                throw new IOException("No audio was received from the station.");
            }

            var elapsed = DateTime.UtcNow - started;
            item.DestinationPath = path;
            item.Name = Path.GetFileName(path);
            item.TotalBytes = result.Bytes;
            item.DownloadedBytes = result.Bytes;
            item.Status = "Complete";
            item.Progress = 100;
            item.Speed = "—";
            item.Detail = $"Recorded {FormatElapsed(elapsed)} — saved to {path}";
        }
        catch (OperationCanceledException)
        {
            // Stop was pressed before the station answered: nothing was recorded.
            TryDelete(path);
            _items.Remove(item);
        }
        catch (Exception ex)
        {
            TryDelete(path);
            _items.Remove(item);
            MessageBox.Show(this, "The recording could not be made:\n\n" + ex.Message, "Record live stream", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _recordingsById.Remove(recordId);
            item.IsRecording = false;
            item.IsBusy = false;
            UpdateSummary();
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path) && new FileInfo(path).Length == 0) File.Delete(path); } catch { }
    }

    private const string RadioUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36";

    // Internet radio (Icecast / Shoutcast): the stream is saved exactly as it arrives, so the file stays playable
    // however abruptly it ends. Returns Bytes = -1 when the address is really an HLS playlist.
    private async Task<(string Path, long Bytes)> RecordDirectAsync(DownloadItem item, DateTime started, CancellationToken ct)
    {
        string path = item.DestinationPath;
        using var handler = new HttpClientHandler { AllowAutoRedirect = true };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, item.Url);
        request.Headers.TryAddWithoutValidation("User-Agent", RadioUserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        request.Headers.TryAddWithoutValidation("Icy-MetaData", "0"); // no song titles mixed into the audio data
        if (Uri.TryCreate(item.Referer, UriKind.Absolute, out var referer)) request.Headers.Referrer = referer;

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        string type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
        if (type.Contains("mpegurl")) return (path, -1);

        string wanted = type switch
        {
            "audio/aac" or "audio/aacp" or "audio/x-aac" => ".aac",
            "audio/ogg" or "application/ogg" or "audio/opus" => ".ogg",
            "audio/mpeg" or "audio/mp3" => ".mp3",
            _ => ""
        };
        if (wanted.Length > 0 && !string.Equals(Path.GetExtension(path), wanted, StringComparison.OrdinalIgnoreCase))
            path = GetUniquePath(Path.ChangeExtension(path, wanted));

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024, useAsync: true);
        byte[] buffer = new byte[32 * 1024];
        long bytes = 0;
        DateTime lastFlush = DateTime.UtcNow, lastUi = DateTime.MinValue;
        try
        {
            while (true)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (read == 0) break; // the station ended the stream
                await file.WriteAsync(buffer.AsMemory(0, read), CancellationToken.None);
                bytes += read;
                var now = DateTime.UtcNow;
                if (now - lastFlush > TimeSpan.FromSeconds(2)) { await file.FlushAsync(CancellationToken.None); lastFlush = now; }
                if (now - lastUi > TimeSpan.FromMilliseconds(500)) { lastUi = now; UpdateRecordingUi(item, started, bytes); }
            }
        }
        catch (OperationCanceledException) { }      // Stop pressed, tab reloaded or closed: keep what was recorded
        catch (Exception) when (bytes > 0) { }      // connection dropped: keep what was recorded
        await file.FlushAsync(CancellationToken.None);
        return (path, bytes);
    }

    // Radio delivered as an HLS playlist: FFmpeg copies the audio into an ADTS (.aac) file, which can be cut at any moment.
    private async Task<(string Path, long Bytes)> RecordHlsAsync(DownloadItem item, DateTime started, CancellationToken ct)
    {
        string? ffmpeg = StreamEngine.FindFfmpeg();
        if (ffmpeg == null)
            throw new InvalidOperationException("FFmpeg is needed to record this stream. Download a video from any site once so Shigaflow installs its helper programs, then try again.");

        string path = item.DestinationPath;
        if (!string.Equals(Path.GetExtension(path), ".aac", StringComparison.OrdinalIgnoreCase))
            path = GetUniquePath(Path.ChangeExtension(path, ".aac"));

        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        foreach (string arg in new[] { "-hide_banner", "-loglevel", "error", "-y", "-user_agent", RadioUserAgent })
            psi.ArgumentList.Add(arg);
        if (Uri.TryCreate(item.Referer, UriKind.Absolute, out var referer))
        {
            psi.ArgumentList.Add("-headers");
            psi.ArgumentList.Add("Referer: " + referer.AbsoluteUri + "\r\n");
        }
        foreach (string arg in new[] { "-i", item.Url, "-vn", "-c:a", "copy", "-f", "adts", path })
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        process.Start();
        using var registration = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
        var errorTask = process.StandardError.ReadToEndAsync();
        while (!process.HasExited)
        {
            await Task.Delay(1000, CancellationToken.None);
            long size = File.Exists(path) ? new FileInfo(path).Length : 0;
            UpdateRecordingUi(item, started, size);
        }
        await process.WaitForExitAsync(CancellationToken.None);
        long bytes = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (!ct.IsCancellationRequested && bytes == 0 && process.ExitCode != 0)
        {
            string error = (await errorTask).Trim();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "FFmpeg could not read this stream." : error);
        }
        return (path, bytes);
    }
}
