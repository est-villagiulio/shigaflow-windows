using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Shigaflow;

/// <summary>
/// Connects the browser extension to Shigaflow without anyone copying an extension ID or running a script.
/// The extension has a FIXED ID (it comes from the "key" in BrowserExtension\manifest.json), so Shigaflow can write the
/// native messaging host registration itself every time it starts: the host manifest (allowed origin = that ID) and the
/// registry entries of Chrome, Edge and other Chromium browsers. What it did is written to
/// %LOCALAPPDATA%\Shigaflow\native-host-registration.log.
/// </summary>
internal static class NativeHostRegistrar
{
    public const string HostName = "com.shigaflow.host";
    public const string ExtensionId = "bighlonfdhdjnodgbehmmihcdhhgacko";
    private const string HostFile = "Shigaflow.NativeHost.exe";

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

    private static readonly StringBuilder Log = new();

    private static void Note(string text) => Log.AppendLine($"{DateTime.Now:HH:mm:ss}  {text}");

    /// <param name="force">True when asked explicitly (installer / --register-browser): always (re)register.</param>
    public static void EnsureRegistered(bool force = false)
    {
        try
        {
            Note("Shigaflow " + (Environment.ProcessPath ?? "?"));

            // A build started from Visual Studio must never take the browser connection away from a setup that
            // already works (for example the installed copy): it only registers when nothing usable is registered.
            if (!force && RunningFromBuildFolder() && ExistingRegistrationWorks())
            {
                Note("Running from a build folder and a working registration already exists: left unchanged.");
                return;
            }

            string? hostExe = FindHostExe();
            if (hostExe == null)
            {
                Note("Native host NOT FOUND. Nothing was registered.");
                return;
            }
            Note("Native host: " + hostExe);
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
            Note("Done.");
        }
        catch (Exception ex)
        {
            Note("FAILED: " + ex.Message);
            Debug.WriteLine("Native host registration failed: " + ex.Message);
        }
        finally
        {
            try { File.WriteAllText(Path.Combine(AppPaths.DataRoot, "native-host-registration.log"), Log.ToString()); } catch { }
        }
    }

    // Does the browser already have a usable registration: manifest present, native host present, fixed ID allowed?
    private static bool ExistingRegistrationWorks()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Google\Chrome\NativeMessagingHosts\" + HostName)
                            ?? Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName);
            string? manifest = key?.GetValue("") as string;
            if (string.IsNullOrWhiteSpace(manifest) || !File.Exists(manifest)) return false;
            using var document = JsonDocument.Parse(File.ReadAllText(manifest));
            string? host = document.RootElement.TryGetProperty("path", out var path) ? path.GetString() : null;
            if (string.IsNullOrWhiteSpace(host) || !File.Exists(host)) return false;
            if (!document.RootElement.TryGetProperty("allowed_origins", out var origins) || origins.ValueKind != JsonValueKind.Array) return false;
            string wanted = $"chrome-extension://{ExtensionId}/";
            return origins.EnumerateArray().Any(o => string.Equals(o.GetString(), wanted, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    // Is this copy of Shigaflow running from a Visual Studio build folder (bin\Debug or bin\Release)?
    private static bool RunningFromBuildFolder()
    {
        string baseDirectory = AppContext.BaseDirectory;
        return baseDirectory.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
               baseDirectory.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> HostCandidates()
    {
        var installed = new List<string>
        {
            Path.Combine(AppPaths.DataRoot, "NativeHost", HostFile),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "NativeHost", HostFile))
        };

        // The NativeHost project's own build output, found by walking up from this program's folder.
        var built = new List<string>();
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int level = 0; level < 7 && directory != null; level++, directory = directory.Parent)
        {
            foreach (string configuration in new[] { "Release", "Debug" })
                built.Add(Path.Combine(directory.FullName, "NativeHost", "bin", configuration, "net8.0-windows", HostFile));
            built.Add(Path.Combine(directory.FullName, "NativeHost", HostFile));
        }

        // Started from Visual Studio: use the host built next to this project; otherwise the installed one.
        return RunningFromBuildFolder() ? built.Concat(installed) : installed.Concat(built);
    }

    private static string? FindHostExe()
    {
        foreach (string candidate in HostCandidates())
        {
            try { if (File.Exists(candidate)) return candidate; } catch { }
        }
        return null;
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
        {
            File.WriteAllText(manifestPath, json, new UTF8Encoding(false));
            Note("Wrote " + manifestPath);
        }
        Note("Allowed origins: " + string.Join(", ", origins));
    }

    // The native host starts this program when it is not running. A build run from Visual Studio does not take over
    // an installed setup's entry, so testing a build never redirects an installed copy.
    private static void WriteAppPath(string hostDirectory)
    {
        string? me = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(me)) return;
        string file = Path.Combine(hostDirectory, "app-path.txt");

        bool hostIsInstalled = hostDirectory.StartsWith(AppPaths.DataRoot, StringComparison.OrdinalIgnoreCase);
        if (File.Exists(file) && hostIsInstalled && RunningFromBuildFolder()) return;
        if (File.Exists(file) && File.ReadAllText(file).Trim() == me) return;
        File.WriteAllText(file, me, new UTF8Encoding(false));
        Note("Wrote " + file);
    }

    private static void SetHostKey(string browserKey, string manifestPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(browserKey + @"\NativeMessagingHosts\" + HostName);
        if (key == null) return;
        if (!string.Equals(key.GetValue("") as string, manifestPath, StringComparison.OrdinalIgnoreCase))
        {
            key.SetValue("", manifestPath);
            Note("Registered for HKCU\\" + browserKey);
        }
    }
}
