using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Desktop;

/// <summary>
/// Phase 0 shell. Deliberately thin: it renders server state obtained over IPC and never
/// touches the database (spec v2 §2.3). All labels are French; the .resx extraction is
/// Phase 1 work and is recorded as such in docs/PHASE0_RESULTS.md.
/// </summary>
public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _refreshing;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;

        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1200);
            var status = await client.StatusAsync();
            if (status is null)
            {
                ShowOffline("Serveur arrêté", "Aucune réponse du service IDEAL.");
                return;
            }

            ServerStateText.Text = "Serveur actif";
            ServerStateText.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
            ServerDetailText.Text = $"Version {status.Version} · protocole {status.ProtocolVersion} · port {status.HttpsPort} · serveur {status.ServerId}";

            StatusPanel.Children.Clear();
            AddRow("Documents", status.DocumentCount.ToString());
            AddRow("Appareils connectés", status.DeviceCount.ToString());
            AddRow("Démarré depuis", FormatUptime(status.UptimeSeconds));
            AddRow("Dernière synchronisation", FormatTimestamp(status.LastSyncAtUtc));
            AddRow("Synchronisation en attente", $"{status.PendingSyncOperations} opération(s)");
            AddRow("État de la base de données", status.DatabaseState);
            AddRow("Dernière sauvegarde", status.LastBackupAtUtc == 0
                ? "aucune"
                : $"{FormatTimestamp(status.LastBackupAtUtc)} — {status.LastBackupState}");
            AddRow("Accès à distance", status.RemoteAccessConfigured ? "configuré" : "non configuré");
            AddRow("Dossier de données", status.DataDirectory);
        }
        catch (Exception ex)
        {
            ShowOffline("Serveur arrêté", ex.Message);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ShowOffline(string title, string detail)
    {
        ServerStateText.Text = title;
        ServerStateText.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
        ServerDetailText.Text = detail;

        StatusPanel.Children.Clear();
        AddRow("Conseil", "Le service IDEAL démarre automatiquement avec Windows.");
    }

    private void AddRow(string label, string value)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var l = new TextBlock
        {
            Text = label,
            Foreground = (Brush)FindResource("MutedBrush"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Top
        };
        var v = new TextBlock
        {
            Text = value,
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        };

        Grid.SetColumn(l, 0);
        Grid.SetColumn(v, 1);
        row.Children.Add(l);
        row.Children.Add(v);
        StatusPanel.Children.Add(row);
    }

    private static string FormatUptime(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours} h {t.Minutes} min"
            : $"{t.Minutes} min {t.Seconds} s";
    }

    private static string FormatTimestamp(long unixMs)
    {
        if (unixMs <= 0) return "jamais";
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void OnBackupClick(object sender, RoutedEventArgs e)
    {
        FeedbackText.Text = "Sauvegarde en cours…";
        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1500);
            var result = await client.CallAsync<BackupResultDto>("backup.create");
            FeedbackText.Text = result is null
                ? "Sauvegarde terminée."
                : $"Sauvegarde {(result.Verified ? "vérifiée" : "non vérifiée")} — {result.DocumentCount} document(s), {result.SizeBytes / 1024} Ko";
        }
        catch (Exception ex)
        {
            FeedbackText.Text = "Échec de la sauvegarde : " + ex.Message;
        }

        await RefreshAsync();
    }
}
