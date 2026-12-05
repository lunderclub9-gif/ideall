using Ideal.Contracts;
using System.Diagnostics;
using System.Windows.Forms;
using Ideal.Ipc;

namespace Ideal.Tray;

/// <summary>
/// Per-user tray process. Windows notifications must come from a user-session process —
/// a service cannot raise toasts (audit C10). This process also supervises the service and
/// reports when it is down, which is the SCM-recovery counterpart on the user side.
/// </summary>
internal static class Program
{
    private static NotifyIcon? _icon;
    private static System.Windows.Forms.Timer? _timer;
    private static bool _reportedDown;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Ouvrir IDEAL", null, (_, _) => LaunchDesktop());
        menu.Items.Add(Strings.tat_du_serveur_53, null, async (_, _) => await ShowStatusAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quitter", null, (_, _) => Application.Exit());

        _icon = new NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "IDEAL",
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += (_, _) => LaunchDesktop();

        _timer = new System.Windows.Forms.Timer { Interval = 15_000 };
        _timer.Tick += async (_, _) => await ProbeAsync();
        _timer.Start();

        _ = ProbeAsync();
        Application.Run();
    }

    private static async Task ProbeAsync()
    {
        using var client = new IpcClient();
        var running = await client.IsServerRunningAsync();

        if (_icon is null) return;
        _icon.Text = running ? "IDEAL — serveur actif" : Strings.IDEAL___serveur_arr_t_54;

        if (!running && !_reportedDown)
        {
            _reportedDown = true;
            _icon.ShowBalloonTip(10_000,
                Strings.IDEAL___serveur_arr_t_54,
                Strings.Le_service_IDEAL_ne_r_pond_pas__Ouvrez_I_55,
                ToolTipIcon.Warning);
        }
        else if (running)
        {
            _reportedDown = false;
        }
    }

    private static async Task ShowStatusAsync()
    {
        using var client = new IpcClient();
        if (!await client.IsServerRunningAsync())
        {
            MessageBox.Show(Strings.Le_service_IDEAL_ne_r_pond_pas_56, "IDEAL",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var status = await client.StatusAsync();
        MessageBox.Show(
            $"Serveur actif\nVersion {status?.Version}\nDocuments : {status?.DocumentCount}\n" +
            $"Derniere synchronisation : {(status?.LastSyncAtUtc > 0 ? "oui" : "jamais")}\n" +
            $"Derniere sauvegarde : {status?.LastBackupState}",
            "IDEAL", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static void LaunchDesktop()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Ideal.Desktop.exe");
        if (File.Exists(exe))
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
    }
}
