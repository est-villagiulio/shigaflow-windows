using System.IO;
using Microsoft.Win32;

namespace Shigaflow;

/// <summary>
/// "Start Shigaflow when I sign in to Windows". The Run entry starts Shigaflow with --minimized, which keeps the window
/// hidden (tray icon only) so nothing pops up on the desktop at boot. Shigaflow also re-checks the entry every time it
/// starts, so a stale entry (the app was moved, reinstalled in another folder, or the entry was cleaned away) repairs itself.
/// </summary>
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Task Manager's "Startup apps" switch lives here; a disabled entry is ignored by Windows even if it exists in Run.
    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "Shigaflow";
    public const string MinimizedArgument = "--minimized";

    public static string CommandFor(string executable) => "\"" + executable + "\" " + MinimizedArgument;

    /// <summary>What the Settings checkbox does: turns startup on (clearing a Task Manager "disabled" switch) or off.</summary>
    public static void Apply(bool enabled)
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (!enabled)
        {
            run.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }
        string executable = Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Could not determine the application executable path.");
        run.SetValue(ValueName, CommandFor(executable));
        ClearDisabledSwitch();
    }

    /// <summary>
    /// Called at every start. When the setting says "start with Windows", makes sure the Run entry exists and points to
    /// this program. Never turns startup on by itself and never touches the entry when the setting is off.
    /// </summary>
    public static void Sync(bool enabled)
    {
        try
        {
            if (!enabled) return;
            string? me = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(me)) return;

            using var run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            string? current = run.GetValue(ValueName) as string;

            // A build started from Visual Studio must not redirect the entry of an installed copy.
            string baseDirectory = AppContext.BaseDirectory;
            bool fromBuildFolder = baseDirectory.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
                                   baseDirectory.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase);
            if (fromBuildFolder && PointsToExistingFile(current)) return;

            string wanted = CommandFor(me);
            if (string.Equals(current, wanted, StringComparison.OrdinalIgnoreCase)) return;
            run.SetValue(ValueName, wanted);
            ClearDisabledSwitch(); // the entry had to be repaired: make sure Windows will actually use it
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Startup entry sync failed: " + ex.Message);
        }
    }

    private static void ClearDisabledSwitch()
    {
        try
        {
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { }
    }

    private static bool PointsToExistingFile(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        string text = command.Trim();
        string path;
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            path = end > 1 ? text[1..end] : text.Trim('"');
        }
        else
        {
            int space = text.IndexOf(' ');
            path = space > 0 ? text[..space] : text;
        }
        try { return File.Exists(path); } catch { return false; }
    }
}
