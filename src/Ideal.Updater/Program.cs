using System.Text.Json;
using Ideal.Security;

var options=new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true};
if(args.Length==0){Console.Error.WriteLine("Commands: generate-key | sign-manifest <path> | verify-manifest <path> <public-key-base64>");return 64;}
switch(args[0])
{
    case "generate-key":
        using(var signer=Ed25519Signer.Create())
        {
            Console.WriteLine("IDEAL_UPDATE_SIGNING_SEED="+Convert.ToBase64String(signer.ExportSeed()));
            Console.WriteLine("IDEAL_UPDATE_PUBLIC_KEY="+Convert.ToBase64String(signer.ExportPublicKey()));
            Console.WriteLine("Store the seed only as a protected GitHub Actions secret. Never commit it.");
        }
        return 0;
    case "sign-manifest":
        if(args.Length<2)return 64;
        var seedText=Environment.GetEnvironmentVariable("IDEAL_UPDATE_SIGNING_SEED");
        if(string.IsNullOrWhiteSpace(seedText)){Console.Error.WriteLine("IDEAL_UPDATE_SIGNING_SEED is not configured.");return 65;}
        var manifest=JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(args[1]),options)??throw new InvalidDataException("Invalid manifest.");
        using(var signer=Ed25519Signer.FromSeed(Convert.FromBase64String(seedText)))
        {
            UpdateManifestVerifier.Sign(manifest,signer);
            File.WriteAllText(args[1],JsonSerializer.Serialize(manifest,options));
        }
        return 0;
    case "install-msi":
        if(args.Length<2||!File.Exists(args[1]))return 64;
        var start=new System.Diagnostics.ProcessStartInfo("msiexec.exe"){UseShellExecute=false};
        start.ArgumentList.Add("/i");start.ArgumentList.Add(Path.GetFullPath(args[1]));start.ArgumentList.Add("/qn");start.ArgumentList.Add("/norestart");
        using(var process=System.Diagnostics.Process.Start(start)??throw new InvalidOperationException("Windows Installer could not start."))
        {
            await process.WaitForExitAsync();
            return process.ExitCode is 0 or 3010?0:process.ExitCode;
        }
    case "verify-manifest":
        if(args.Length<3)return 64;
        var candidate=JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(args[1]),options)??throw new InvalidDataException("Invalid manifest.");
        var publicKey=Convert.FromBase64String(args[2]);
        var valid=UpdateManifestVerifier.Verify(candidate,publicKey,out var error);
        Console.WriteLine(valid?"Signature valid.":error);
        return valid?0:5;
    default:
        Console.Error.WriteLine("Unknown command.");
        return 64;
}
