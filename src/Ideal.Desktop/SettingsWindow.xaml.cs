using System.Windows;

namespace Ideal.Desktop;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {typeof(App).Assembly.GetName().Version?.ToString() ?? "—"}";
        StartWithWindowsCheckBox.IsChecked = Autostart.IsTrayRegistered();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        try
        {
            Autostart.SetTrayRegistered(StartWithWindowsCheckBox.IsChecked == true);
            SettingsFeedback.Text = "Paramètres enregistrés.";
        }
        catch (Exception ex)
        {
            SettingsFeedback.Text = "Impossible d’enregistrer : " + ex.Message;
        }
    }
}
