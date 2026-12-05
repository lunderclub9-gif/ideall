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
