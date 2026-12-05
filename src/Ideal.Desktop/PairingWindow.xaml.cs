using System.Text.Json.Nodes;
using System.Windows;
using Ideal.Contracts;
using Ideal.Ipc;

namespace Ideal.Desktop;

public partial class PairingWindow : Window
{
    private string? _pairingId;
    private PairingBeginResultDto? _session;

    public PairingWindow()
    {
        InitializeComponent();
        Loaded += async (_,_)=>await BeginAsync();
        Closed += async (_,_)=>await CancelIfPendingAsync();
    }

    private async Task BeginAsync()
    {
        try
        {
            using var client=new IpcClient();await client.ConnectAsync(2000);
            _session=await client.CallAsync<PairingBeginResultDto>("pairing.begin",new JsonObject{["deviceName"]="IDEAL Companion"});
            if(_session is null)throw new InvalidOperationException("Le serveur n'a pas cr\u00E9\u00E9 la session d'appairage.");
            _pairingId=_session.PairingId;PairingIdText.Text=_session.PairingId;PairCode.Text=_session.Code;PairSas.Text=_session.ShortAuthenticationString;
            ServerAddress.Text=$"https://{_session.ServerHost}:{_session.ServerPort}";
            ServerFingerprint.Text=_session.ServerFingerprint;
            PairingFeedback.Text=$"Valide jusqu'au {DateTimeOffset.FromUnixTimeMilliseconds(_session.ExpiresAtUtc).ToLocalTime():g}. Entrez les informations dans Android et comparez l'empreinte.";
        }
        catch(Exception ex){PairingFeedback.Text="Impossible de d\u00E9marrer l'appairage : "+ex.Message;}
    }

    private void OnCopyPairingInfo(object sender,RoutedEventArgs e)
    {
        Clipboard.SetText($"Serveur: {ServerAddress.Text}\nSession: {PairingIdText.Text}\nCode: {PairCode.Text}\nSAS: {PairSas.Text}\nEmpreinte TLS: {ServerFingerprint.Text}");
        PairingFeedback.Text="Informations copi\u00E9es.";
    }

    private async void OnCancelPairing(object sender,RoutedEventArgs e)
    {
        await CancelIfPendingAsync();Close();
    }

    private async Task CancelIfPendingAsync()
    {
        if(string.IsNullOrWhiteSpace(_pairingId))return;
        try{using var client=new IpcClient();await client.ConnectAsync(1000);await client.CallAsync<object>("pairing.cancel",new JsonObject{["pairingId"]=_pairingId});}
        catch{}
        _pairingId=null;
    }
}
