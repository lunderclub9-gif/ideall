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
                ShowOffline("Serveur indisponible", "Le service IDEAL ne répond pas.");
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
            await RefreshPartiesAsync(client);
            EmployeesList.ItemsSource = await client.CallAsync<List<EmployeeDto>>("employee.list") ?? new List<EmployeeDto>();
            ProjectsList.ItemsSource = await client.CallAsync<List<ProjectDto>>("project.list") ?? new List<ProjectDto>();
            FeedbackText.Text = $"Dernière actualisation : {DateTime.Now:HH:mm:ss}";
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
            FeedbackText.Text = "Document créé avec succès.";
            await RefreshAsync();
        }
        catch (Exception ex) { FeedbackText.Text = "Création impossible : " + ex.Message; }
    }

    private async void OnDeleteDocumentClick(object sender, RoutedEventArgs e)
    {
        if (DocumentsList.SelectedItem is not DocumentDto document)
        {
            FeedbackText.Text = "Sélectionnez un document à supprimer.";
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
            FeedbackText.Text = "Document supprimé.";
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
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); await RefreshPartiesAsync(client); FeedbackText.Text = "Clients et fournisseurs actualisés."; }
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
            PartyNameInput.Clear(); FeedbackText.Text = $"{label} créé avec succès."; await RefreshPartiesAsync(client);
        }
        catch (Exception ex) { FeedbackText.Text = $"Création du {label.ToLowerInvariant()} impossible : " + ex.Message; }
    }

    private async void OnRefreshEmployeesClick(object sender, RoutedEventArgs e)
    {
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); EmployeesList.ItemsSource = await client.CallAsync<List<EmployeeDto>>("employee.list") ?? new List<EmployeeDto>(); FeedbackText.Text = "Employés actualisés."; }
        catch (Exception ex) { FeedbackText.Text = "Actualisation des employés impossible : " + ex.Message; }
    }

    private async void OnCreateEmployeeClick(object sender, RoutedEventArgs e)
    {
        var first = EmployeeFirstNameInput.Text.Trim(); var last = EmployeeLastNameInput.Text.Trim();
        if (first.Length == 0 || last.Length == 0) { FeedbackText.Text = "Le prénom et le nom sont obligatoires."; return; }
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); await client.CallAsync<EmployeeDto>("employee.create", new JsonObject { ["firstName"] = first, ["lastName"] = last }); EmployeeFirstNameInput.Clear(); EmployeeLastNameInput.Clear(); FeedbackText.Text = "Employé créé avec succès."; await RefreshAsync(); }
        catch (Exception ex) { FeedbackText.Text = "Création de l’employé impossible : " + ex.Message; }
    }

    private async void OnRefreshProjectsClick(object sender, RoutedEventArgs e)
    {
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); ProjectsList.ItemsSource = await client.CallAsync<List<ProjectDto>>("project.list") ?? new List<ProjectDto>(); FeedbackText.Text = "Projets actualisés."; }
        catch (Exception ex) { FeedbackText.Text = "Actualisation des projets impossible : " + ex.Message; }
    }

    private async void OnCreateProjectClick(object sender, RoutedEventArgs e)
    {
        var name = ProjectNameInput.Text.Trim(); if (name.Length == 0) { FeedbackText.Text = "Le nom du projet est obligatoire."; return; }
        try { using var client = new IpcClient(); await client.ConnectAsync(1500); await client.CallAsync<ProjectDto>("project.create", new JsonObject { ["name"] = name }); ProjectNameInput.Clear(); FeedbackText.Text = "Projet créé avec succès."; await RefreshAsync(); }
        catch (Exception ex) { FeedbackText.Text = "Création du projet impossible : " + ex.Message; }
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
                ? "La sauvegarde n’a pas pu être vérifiée."
                : $"Sauvegarde vérifiée — {result.DocumentCount} document(s), {result.SizeBytes / 1024} Ko.";
            await RefreshAsync();
        }
        catch (Exception ex) { FeedbackText.Text = "Échec de la sauvegarde : " + ex.Message; }
    }

    private void OnOpenBusinessManagement(object sender, RoutedEventArgs e)
    {
        var window = new BusinessManagementWindow { Owner = this };
        window.ShowDialog();
    }

    private static string FormatTimestamp(long unixMs) => unixMs <= 0
        ? "Jamais"
        : DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("dd/MM HH:mm");
}
