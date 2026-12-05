using System.Text.Json;
using System.Windows;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Desktop;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Autostart.EnsureTrayRegistered();

        Window window;
        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1500);
            var reply = await client.CallAsync("setup.status");
            // A configured server answers E-SETUP-0002 here; both cases mean "no setup screen".
            var state = reply.Ok
                ? reply.Result?.Deserialize<SetupStatusDto>(IpcFraming.JsonOptions)?.State
                : "ready";

            window = state is "unprovisioned" or "pending" ? new SetupWindow() : new MainWindow();
        }
        catch
        {
            // Service absent or still starting: the main shell explains the state honestly.
            window = new MainWindow();
        }

        MainWindow = window;
        window.Show();
    }
}
