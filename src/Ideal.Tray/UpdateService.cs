using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ideal.Security;

namespace Ideal.Tray;

internal sealed class UpdateService
{
    private const string ManifestUrl="https://github.com/lunderclub9-gif/ideall/releases/latest/download/update-manifest.json";
    private static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(10)};
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);

    public async Task<bool> CheckAndInstallAsync(string appDirectory,CancellationToken cancellationToken=default)
    {
        var keyPath=Path.Combine(appDirectory,"update-public-key.txt");
        if(!File.Exists(keyPath))return false; // Updates remain disabled until a maintainer provisions the release trust key.
        var publicKey=Convert.FromBase64String((await File.ReadAllTextAsync(keyPath,cancellationToken)).Trim());
        if(publicKey.Length!=32)throw new InvalidDataException("IDEAL update trust key is invalid.");
        using var manifestResponse=await Http.GetAsync(ManifestUrl,HttpCompletionOption.ResponseHeadersRead,cancellationToken);
        manifestResponse.EnsureSuccessStatusCode();
        var manifestJson=await manifestResponse.Content.ReadAsStringAsync(cancellationToken);
        var manifest=JsonSerializer.Deserialize<UpdateManifest>(manifestJson,JsonOptions)??throw new InvalidDataException("Update manifest is empty.");
        if(!UpdateManifestVerifier.Verify(manifest,publicKey,out var error))throw new CryptographicException(error??"Update signature invalid.");
        var current=Assembly.GetEntryAssembly()?.GetName().Version??new Version(0,0,0);
        if(!Version.TryParse(manifest.Version,out var next)||next<=current)return false;

        var path=Path.Combine(Path.GetTempPath(),"IDEAL-"+manifest.Version+".msi");
        using(var response=await Http.GetAsync(manifest.ArtifactUrl,HttpCompletionOption.ResponseHeadersRead,cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long length&&length!=manifest.SizeBytes)throw new InvalidDataException("Update package size does not match the signed manifest.");
            await using var input=await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,1024*128,true);
            await input.CopyToAsync(output,cancellationToken);
        }
        var info=new FileInfo(path);
        if(info.Length!=manifest.SizeBytes)throw new InvalidDataException("Downloaded update size does not match the signed manifest.");
        await using(var stream=File.OpenRead(path))
        {
            var hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,cancellationToken));
            if(!hash.Equals(manifest.Sha256,StringComparison.OrdinalIgnoreCase))throw new CryptographicException("Update package SHA-256 verification failed.");
        }
        var start=new ProcessStartInfo("msiexec.exe")
        {
            UseShellExecute=true,
            Verb="runas",
            WindowStyle=ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("/i");start.ArgumentList.Add(path);start.ArgumentList.Add("/qn");start.ArgumentList.Add("/norestart");
        using var process=Process.Start(start)??throw new InvalidOperationException("Windows Installer could not be started.");
        await process.WaitForExitAsync(cancellationToken);
        if(process.ExitCode is not(0 or 3010))throw new InvalidOperationException("Windows Installer failed with exit code "+process.ExitCode+".");
        return true;
    }
}
