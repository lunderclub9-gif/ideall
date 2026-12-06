using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Desktop;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _refreshing;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1500);
            var status = await client.StatusAsync();
            if (status is null)
            {
                ShowOffline("Serveur indisponible", "Le service IDEAL ne r\u00E9pond pas.");
                return;
            }

            ServerStateText.Text = "Serveur actif";
            ServerStateText.Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
            DocumentCountText.Text = status.DocumentCount.ToString();
            DeviceCountText.Text = status.DeviceCount.ToString();
            SyncText.Text = FormatTimestamp(status.LastSyncAtUtc);
            BackupText.Text = status.LastBackupAtUtc <= 0 ? "Aucune" : FormatTimestamp(status.LastBackupAtUtc);
            var documents = await client.CallAsync<List<DocumentDto>>("document.list") ?? new List<DocumentDto>();
            DocumentsList.ItemsSource = documents;
            var nowUtc = DateTimeOffset.UtcNow;
            var events = await client.CallAsync<List<CalendarEventDto>>("calendar.events", new JsonObject
            {
                ["fromUtc"] = nowUtc.AddDays(-365).ToUnixTimeMilliseconds(),
                ["toUtc"] = nowUtc.AddDays(90).ToUnixTimeMilliseconds()
            }) ?? new List<CalendarEventDto>();
            var activeEvents = events.Where(x => x.Status is "pending" or "snoozed").OrderBy(x => x.DueAtUtc).ToList();
            var nowMs = nowUtc.ToUnixTimeMilliseconds();
            var dayStart = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
            var dayEnd = new DateTimeOffset(DateTime.Today.AddDays(1)).ToUnixTimeMilliseconds();
            TodayRemindersList.ItemsSource = activeEvents.Where(x => x.DueAtUtc >= nowMs && x.DueAtUtc < dayEnd).Take(8).ToList();
            OverdueRemindersList.ItemsSource = activeEvents.Where(x => x.DueAtUtc < nowMs).Take(8).ToList();
            UpcomingRemindersList.ItemsSource = activeEvents.Where(x => x.DueAtUtc >= dayEnd).Take(8).ToList();
            PendingTasksList.ItemsSource = (await client.CallAsync<List<TaskDto>>("task.list", new JsonObject
            {
                ["status"] = "open"
            }) ?? new List<TaskDto>()).Take(8).ToList();
            FeedbackText.Text = $"Derni\u00E8re actualisation : {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            ShowOffline("Serveur indisponible", ex.Message);
        }
        finally { _refreshing = false; }
    }

    private void ShowOffline(string title, string detail)
    {
        ServerStateText.Text = title;
        ServerStateText.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
        DocumentCountText.Text = "—";
        DeviceCountText.Text = "—";
        SyncText.Text = "—";
        BackupText.Text = "—";
        FeedbackText.Text = detail;
        DocumentsList.ItemsSource = null;
        TodayRemindersList.ItemsSource = null;
        OverdueRemindersList.ItemsSource = null;
        UpcomingRemindersList.ItemsSource = null;
        PendingTasksList.ItemsSource = null;
    }

    private async void OnCreateDocumentClick(object sender, RoutedEventArgs e)
    {
        var title = TitleInput.Text.Trim();
        if (title.Length == 0)
        {
            FeedbackText.Text = "Le titre du document est obligatoire.";
            TitleInput.Focus();
            return;
        }

        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1500);
            await client.CallAsync<DocumentDto>("document.create", new JsonObject
            {
                ["title"] = title,
                ["folder"] = string.IsNullOrWhiteSpace(FolderInput.Text) ? null : FolderInput.Text.Trim()
            });
            TitleInput.Clear();
            FolderInput.Clear();
            FeedbackText.Text = "Document cr\u00E9\u00E9 avec succ\u00E8s.";
            await RefreshAsync();
        }
        catch (Exception ex) { FeedbackText.Text = "Cr\u00E9ation impossible : " + ex.Message; }
    }

    private async void OnDeleteDocumentClick(object sender, RoutedEventArgs e)
    {
        if (DocumentsList.SelectedItem is not DocumentDto document)
        {
            FeedbackText.Text = "S\u00E9lectionnez un document \u00E0 supprimer.";
            return;
        }
        if (MessageBox.Show($"Supprimer « {document.Title} » ?", "Confirmation", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1500);
            await client.CallAsync<DocumentDto>("document.delete", new JsonObject
            {
                ["id"] = document.Id,
                ["baseRev"] = document.Rev
            });
            FeedbackText.Text = "Document supprim\u00E9.";
            await RefreshAsync();
        }
        catch (Exception ex) { FeedbackText.Text = "Suppression impossible : " + ex.Message; }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshPartiesAsync(IpcClient client)
    {
        ClientsList.ItemsSource = await client.CallAsync<List<ClientDto>>("client.list") ?? new List<ClientDto>();
        SuppliersList.ItemsSource = await client.CallAsync<List<SupplierDto>>("supplier.list") ?? new List<SupplierDto>();
    }

    private async void OnRefreshPartiesClick(object sender, RoutedEventArgs e)
    {
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); await RefreshPartiesAsync(client); FeedbackText.Text = "Clients et fournisseurs actualis\u00E9s."; }
        catch (Exception ex) { FeedbackText.Text = "Actualisation impossible : " + ex.Message; }
    }

    private async void OnCreateClientClick(object sender, RoutedEventArgs e) => await CreatePartyAsync("client.create", "Client");
    private async void OnCreateSupplierClick(object sender, RoutedEventArgs e) => await CreatePartyAsync("supplier.create", "Fournisseur");

    private async Task CreatePartyAsync(string method, string label)
    {
        var name = PartyNameInput.Text.Trim();
        if (name.Length == 0) { FeedbackText.Text = $"Le nom du {label.ToLowerInvariant()} est obligatoire."; PartyNameInput.Focus(); return; }
        try
        {
            using var client = new IpcClient(); await client.ConnectAsync(1500);
            await client.CallAsync<object>(method, new JsonObject { ["name"] = name });
            PartyNameInput.Clear(); FeedbackText.Text = $"{label} cr\u00E9\u00E9 avec succ\u00E8s."; await RefreshPartiesAsync(client);
        }
        catch (Exception ex) { FeedbackText.Text = $"Cr\u00E9ation du {label.ToLowerInvariant()} impossible : " + ex.Message; }
    }

    private async void OnRefreshEmployeesClick(object sender, RoutedEventArgs e)
    {
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); EmployeesList.ItemsSource = await client.CallAsync<List<EmployeeDto>>("employee.list") ?? new List<EmployeeDto>(); FeedbackText.Text = "Employ\u00E9s actualis\u00E9s."; }
        catch (Exception ex) { FeedbackText.Text = "Actualisation des employ\u00E9s impossible : " + ex.Message; }
    }

    private async void OnCreateEmployeeClick(object sender, RoutedEventArgs e)
    {
        var first = EmployeeFirstNameInput.Text.Trim(); var last = EmployeeLastNameInput.Text.Trim();
        if (first.Length == 0 || last.Length == 0) { FeedbackText.Text = "Le pr\u00E9nom et le nom sont obligatoires."; return; }
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); await client.CallAsync<EmployeeDto>("employee.create", new JsonObject { ["firstName"] = first, ["lastName"] = last }); EmployeeFirstNameInput.Clear(); EmployeeLastNameInput.Clear(); FeedbackText.Text = "Employ\u00E9 cr\u00E9\u00E9 avec succ\u00E8s."; await RefreshAsync(); }
        catch (Exception ex) { FeedbackText.Text = "Cr\u00E9ation de l’employ\u00E9 impossible : " + ex.Message; }
    }

    private async void OnRefreshProjectsClick(object sender, RoutedEventArgs e)
    {
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); ProjectsList.ItemsSource = await client.CallAsync<List<ProjectDto>>("project.list") ?? new List<ProjectDto>(); FeedbackText.Text = "Projets actualis\u00E9s."; }
        catch (Exception ex) { FeedbackText.Text = "Actualisation des projets impossible : " + ex.Message; }
    }

    private async void OnCreateProjectClick(object sender, RoutedEventArgs e)
    {
        var name = ProjectNameInput.Text.Trim(); if (name.Length == 0) { FeedbackText.Text = "Le nom du projet est obligatoire."; return; }
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); await client.CallAsync<ProjectDto>("project.create", new JsonObject { ["name"] = name }); ProjectNameInput.Clear(); FeedbackText.Text = "Projet cr\u00E9\u00E9 avec succ\u00E8s."; await RefreshAsync(); }
        catch (Exception ex) { FeedbackText.Text = "Cr\u00E9ation du projet impossible : " + ex.Message; }
    }

    private async void OnBackupClick(object sender, RoutedEventArgs e)
    {
        FeedbackText.Text = "Sauvegarde en cours…";
        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(1500);
            var result = await client.CallAsync<BackupResultDto>("backup.create");
            FeedbackText.Text = result is null || !result.Verified
                ? "La sauvegarde n’a pas pu \u00EAtre v\u00E9rifi\u00E9e."
                : $"Sauvegarde v\u00E9rifi\u00E9e — {result.DocumentCount} document(s), {result.SizeBytes / 1024} Ko.";
            await RefreshAsync();
        }
        catch (Exception ex) { FeedbackText.Text = "\u00C9chec de la sauvegarde : " + ex.Message; }
    }

    private void OnOpenPairing(object sender,RoutedEventArgs e)
    {
        var window=new PairingWindow { Owner=this };
        window.ShowDialog();
    }

    private void OnDashboard(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    private void OnOpenDocuments(object sender, RoutedEventArgs e) => DocumentsList.Focus();

    private void OnOpenReminders(object sender, RoutedEventArgs e) => OpenBusinessSection("Rappels");
    private void OnOpenCalendar(object sender, RoutedEventArgs e) => OpenBusinessSection("Calendrier");
    private void OnOpenTasks(object sender, RoutedEventArgs e) => OpenBusinessSection("Tâches");

    private void OpenBusinessSection(string section)
    {
        var window = new BusinessManagementWindow { Owner = this };
        window.SelectV1Section(section);
        window.ShowDialog();
        _ = RefreshAsync();
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow { Owner = this };
        window.ShowDialog();
    }

    private void OnOpenBusinessManagement(object sender, RoutedEventArgs e) => OpenBusinessSection("Rappels");

    private static string FormatTimestamp(long unixMs) => unixMs <= 0
        ? "Jamais"
        : DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("dd/MM HH:mm");
}
