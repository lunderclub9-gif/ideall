using System.IO;
using Microsoft.Win32;

namespace Ideal.Desktop;

/// <summary>
/// Spec v2 §10.1: the tray is added to the *current user's* Run key at first launch.
/// Per-user registration avoids the installer writing into every profile, and a standard
/// user can undo it from Task Manager.
/// </summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "IDEAL";

    public static bool IsTrayRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName) is string command && !string.IsNullOrWhiteSpace(command);
        }
        catch { return false; }
    }

    public static void SetTrayRegistered(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (enabled) { EnsureTrayRegistered(); return; }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { throw; }
    }

    public static void EnsureTrayRegistered()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var tray = Path.Combine(AppContext.BaseDirectory, "Ideal.Tray.exe");
            if (!File.Exists(tray)) return;

            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            key?.SetValue(ValueName, $"\"{tray}\"");
        }
        catch
        {
            // Autostart is a convenience; failing to register it must never block startup.
        }
    }
}
