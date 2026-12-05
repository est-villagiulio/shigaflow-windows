using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Shigaflow;

/// <summary>
/// Connects the browser extension to Shigaflow without anyone copying an extension ID.
/// The extension has a FIXED ID (it comes from the "key" in BrowserExtension\manifest.json), so Shigaflow can write the
/// native messaging host registration itself every time it starts: the host manifest (allowed origin = that ID) and the
/// registry entries of Chrome, Edge and other Chromium browsers. Nothing happens if the native host is not installed.
/// </summary>
internal static class NativeHostRegistrar
{
    public const string HostName = "com.shigaflow.host";
    public const string ExtensionId = "bighlonfdhdjnodgbehmmihcdhhgacko";

    // Chrome and Edge are always registered; the others only when that browser has been used on this account.
    private static readonly string[] AlwaysBrowsers =
    {
        @"Software\Google\Chrome",
        @"Software\Microsoft\Edge"
    };

    private static readonly string[] OptionalBrowsers =
    {
        @"Software\Google\Chrome Beta", @"Software\Google\Chrome SxS",
        @"Software\Microsoft\Edge Beta", @"Software\Microsoft\Edge Dev", @"Software\Microsoft\Edge SxS",
        @"Software\BraveSoftware\Brave-Browser", @"Software\Vivaldi", @"Software\Chromium", @"Software\Opera Software"
    };

    public static void EnsureRegistered()
    {
        try
        {
            string? hostExe = FindHostExe();
            if (hostExe == null) return;
            string hostDirectory = Path.GetDirectoryName(hostExe)!;
            string manifestPath = Path.Combine(hostDirectory, HostName + ".json");

            WriteHostManifest(manifestPath, hostExe);
            WriteAppPath(hostDirectory);
            foreach (string browser in AlwaysBrowsers) SetHostKey(browser, manifestPath);
            foreach (string browser in OptionalBrowsers)
            {
                using var installed = Registry.CurrentUser.OpenSubKey(browser);
                if (installed != null) SetHostKey(browser, manifestPath);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Native host registration failed: " + ex.Message);
        }
    }

    private static string? FindHostExe()
    {
        string[] candidates =
        {
            Path.Combine(AppPaths.DataRoot, "NativeHost", "Shigaflow.NativeHost.exe"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "NativeHost", "Shigaflow.NativeHost.exe"))
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static void WriteHostManifest(string manifestPath, string hostExe)
    {
        var origins = new List<string> { $"chrome-extension://{ExtensionId}/" };
        // Keep origins an earlier registration allowed: a copy of the extension loaded before the fixed ID existed
        // keeps working until it is reloaded.
        try
        {
            if (File.Exists(manifestPath))
            {
                using var existing = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (existing.RootElement.TryGetProperty("allowed_origins", out var array) && array.ValueKind == JsonValueKind.Array)
                {
                    foreach (var element in array.EnumerateArray())
                    {
                        string? origin = element.GetString();
                        if (!string.IsNullOrWhiteSpace(origin) && origin.StartsWith("chrome-extension://", StringComparison.Ordinal) &&
                            !origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
                            origins.Add(origin);
                    }
                }
            }
        }
        catch { }

        var manifest = new Dictionary<string, object>
        {
            ["name"] = HostName,
            ["description"] = "Shigaflow native messaging host",
            ["path"] = hostExe,
            ["type"] = "stdio",
            ["allowed_origins"] = origins
        };
        string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        if (!File.Exists(manifestPath) || File.ReadAllText(manifestPath) != json)
            File.WriteAllText(manifestPath, json, new UTF8Encoding(false));
    }

    // The native host starts this program when it is not running. Only an installed copy (next to the NativeHost
    // folder) replaces an existing entry, so running a build from Visual Studio never redirects an installed setup.
    private static void WriteAppPath(string hostDirectory)
    {
        string? me = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(me)) return;
        string file = Path.Combine(hostDirectory, "app-path.txt");

        static string ParentOf(string path) => Path.GetFullPath(Path.Combine(path, "..")).TrimEnd('\\');
        bool installedLayout = string.Equals(ParentOf(Path.GetDirectoryName(me)!), ParentOf(hostDirectory), StringComparison.OrdinalIgnoreCase);
        if (File.Exists(file) && !installedLayout) return;
        if (File.Exists(file) && File.ReadAllText(file).Trim() == me) return;
        File.WriteAllText(file, me, new UTF8Encoding(false));
    }

    private static void SetHostKey(string browserKey, string manifestPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(browserKey + @"\NativeMessagingHosts\" + HostName);
        if (key == null) return;
        if (!string.Equals(key.GetValue("") as string, manifestPath, StringComparison.OrdinalIgnoreCase))
            key.SetValue("", manifestPath);
    }
}
