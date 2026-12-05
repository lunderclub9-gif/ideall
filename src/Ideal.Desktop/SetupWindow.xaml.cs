using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Desktop;

/// <summary>
/// First-run screen. It is an ordinary IPC client: the desktop never touches the database
/// or the keyvault, and the service refuses every data method until this completes.
/// </summary>
public partial class SetupWindow : Window
{
    private string? _setupId;

    public SetupWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => PassphraseBox.Focus();
    }

    private async void OnCreateClick(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        StatusText.Text = "Création de la clé en cours…";
        CreateButton.IsEnabled = false;

        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(5000);

            var reply = await client.CallAsync("setup.begin", new JsonObject
            {
                ["passphrase"] = PassphraseBox.Password,
                ["confirmation"] = PassphraseConfirmBox.Password
            });

            if (!reply.Ok || reply.Result is null)
            {
                ErrorText.Text = reply.Error ?? "La configuration a échoué.";
                StatusText.Text = "";
                return;
            }

            var result = reply.Result.Deserialize<SetupBeginResultDto>(IpcFraming.JsonOptions)!;
            _setupId = result.SetupId;
            RecoveryCodeBox.Text = result.RecoveryCode;

            // Clear the passphrase from the UI as soon as the service holds the wrap.
            PassphraseBox.Clear();
            PassphraseConfirmBox.Clear();

            Step1Panel.Visibility = Visibility.Collapsed;
            Step2Panel.Visibility = Visibility.Visible;
            StatusText.Text = "";
            ReentryBox.Focus();
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Le service IDEAL n'a pas répondu : " + ex.Message;
            StatusText.Text = "";
        }
        finally
        {
            CreateButton.IsEnabled = true;
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(RecoveryCodeBox.Text);
            StatusText.Text = "Code copié. Collez-le dans votre gestionnaire de mots de passe, puis effacez le presse-papiers.";
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Copie impossible : " + ex.Message;
        }
    }

    private async void OnFinishClick(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";

        if (_setupId is null)
        {
            ErrorText.Text = "Aucune configuration en cours.";
            return;
        }

        if (SavedCheck.IsChecked != true)
        {
            ErrorText.Text = "Cochez la case pour confirmer que vous avez noté le code.";
            return;
        }

        FinishButton.IsEnabled = false;
        StatusText.Text = "Enregistrement de la configuration…";

        try
        {
            using var client = new IpcClient();
            await client.ConnectAsync(5000);

            var reply = await client.CallAsync("setup.confirm", new JsonObject
            {
                ["setupId"] = _setupId,
                ["code"] = ReentryBox.Text
            });

            if (!reply.Ok)
            {
                ErrorText.Text = reply.Error ?? "Le code ne correspond pas.";
                StatusText.Text = "";
                return;
            }

            MessageBox.Show(this,
                "La bibliothèque est créée et le serveur démarre.\n\nConservez votre code de récupération : il ne sera plus jamais affiché.",
                "Configuration terminée", MessageBoxButton.OK, MessageBoxImage.Information);

            var main = new MainWindow();
            Application.Current.MainWindow = main;
            main.Show();
            Close();
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Le service IDEAL n'a pas répondu : " + ex.Message;
            StatusText.Text = "";
            FinishButton.IsEnabled = true;
        }
    }
}
