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
    private static System.Windows.Forms.Timer? _updateTimer;
    private static System.Windows.Forms.Timer? _timer;
    private static bool _reportedDown;
    private static readonly HashSet<string> ShownNotifications = new(StringComparer.Ordinal);
    private static string? CurrentNotificationId;
    private static DateTime LastBusinessReminderRefreshUtc=DateTime.MinValue;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Ouvrir IDEAL", null, (_, _) => LaunchDesktop());
        menu.Items.Add(Strings.tat_du_serveur_53, null, async (_, _) => await ShowStatusAsync());
        menu.Items.Add("Notifications", null, async (_, _) => await ShowNotificationsAsync());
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
        _icon.BalloonTipClicked += async (_, _) => await MarkCurrentNotificationReadAsync();

        _timer = new System.Windows.Forms.Timer { Interval = 15_000 };
        _timer.Tick += async (_, _) => await ProbeAsync();
        _timer.Start();
        _updateTimer=new System.Windows.Forms.Timer{Interval=6*60*60*1000};
        _updateTimer.Tick+=async (_,_)=>await CheckUpdatesAsync();
        _updateTimer.Start();
        _=Task.Run(async()=>{await Task.Delay(TimeSpan.FromSeconds(45));await CheckUpdatesAsync();});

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
            await ShowNextNotificationAsync();
        }
    }

    private static async Task CheckUpdatesAsync()
    {
        try
        {
            var updater=new UpdateService();
            if(await updater.CheckAndInstallAsync(AppContext.BaseDirectory))
            {
                if(_icon is not null)_icon.ShowBalloonTip(5000,"IDEAL","Mise \u00E0 jour install\u00E9e. Red\u00E9marrage de l'application.",ToolTipIcon.Info);
                Application.Restart();
                Application.Exit();
            }
        }
        catch(Exception ex)
        {
            if(_icon is not null)_icon.ShowBalloonTip(5000,"IDEAL — Mise \u00E0 jour",ex.Message.Length>220?ex.Message[..220]:ex.Message,ToolTipIcon.Warning);
        }
    }

    private static async Task ShowNextNotificationAsync()
    {
        if (_icon is null || CurrentNotificationId is not null) return;
        try
        {
            using var client=new IpcClient();await client.ConnectAsync(1000);
            if(DateTime.UtcNow-LastBusinessReminderRefreshUtc>TimeSpan.FromHours(1))
            {
                await client.CallAsync<object>("calendar.refresh",new System.Text.Json.Nodes.JsonObject{["lookAheadDays"]=45});
                LastBusinessReminderRefreshUtc=DateTime.UtcNow;
            }
            var notifications=await client.CallAsync<List<NotificationDto>>("calendar.notifications",new System.Text.Json.Nodes.JsonObject{["unreadOnly"]=true});
            var next=notifications?.FirstOrDefault(n=>!ShownNotifications.Contains(n.Id));
            if(next is null)return;
            CurrentNotificationId=next.Id;ShownNotifications.Add(next.Id);
            var body=string.IsNullOrWhiteSpace(next.Body)?next.Title:next.Title+" — "+next.Body;
            _icon.ShowBalloonTip(10000,"IDEAL — rappel",body.Length>240?body[..240]:body,ToolTipIcon.Info);
        }
        catch { }
    }

    private static async Task MarkCurrentNotificationReadAsync()
    {
        var id=CurrentNotificationId;CurrentNotificationId=null;
        if(string.IsNullOrWhiteSpace(id))return;
        try{using var client=new IpcClient();await client.ConnectAsync(1000);await client.CallAsync<object>("calendar.notification.read",new System.Text.Json.Nodes.JsonObject{["id"]=id});}
        catch { }
    }

    private static async Task ShowNotificationsAsync()
    {
        try
        {
            using var client=new IpcClient();await client.ConnectAsync(1500);
            var notifications=await client.CallAsync<List<NotificationDto>>("calendar.notifications",new System.Text.Json.Nodes.JsonObject{["unreadOnly"]=true});
            if(notifications is null||notifications.Count==0){MessageBox.Show("Aucune notification non lue.","IDEAL",MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
            var message=string.Join(Environment.NewLine,notifications.Take(20).Select(n=>$"• {n.Title} — {n.Body}"));
            MessageBox.Show(message,"IDEAL — Notifications",MessageBoxButtons.OK,MessageBoxIcon.Information);
            foreach(var item in notifications)await client.CallAsync<object>("calendar.notification.read",new System.Text.Json.Nodes.JsonObject{["id"]=item.Id});
            CurrentNotificationId=null;ShownNotifications.Clear();
        }
        catch(Exception ex){MessageBox.Show("Impossible de charger les notifications : "+ex.Message,"IDEAL",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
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
