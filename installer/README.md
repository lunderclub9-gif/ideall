# IDEAL — Windows installer (Phase 1)

Per-machine MSI built with **WiX Toolset v5** (`Ideal.Installer.wixproj`, `Package.wxs`).
It installs three executables, registers the Windows service, creates the data directory
with least-privilege ACLs, adds the LAN firewall rule and a Start-menu shortcut.

## Build

On a Windows 11 machine with the .NET 10 SDK:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-msi.ps1 -Version 0.1.0
# → installer\bin\x64\Release\IDEAL-0.1.0.msi
```

The script publishes `Ideal.Server`, `Ideal.Desktop` and `Ideal.Tray` as **self-contained**
`win-x64` applications into `installer\publish\win-x64`, then compiles the MSI. The .NET
10 runtime is bundled, so a separate .NET runtime installation is not required on the target PC.

`installer\publish\` and `installer\bin\` are build output and are not committed.

### Linux build hosts

The payload can be published from Linux (`dotnet publish -r win-x64` works and was
verified), but **WiX refuses to run off Windows**:

```
wix.exe : warning WIX0000: The WiX Toolset only supports Windows.
```

So the MSI itself can only be produced and tested on Windows. This host could not build
it, and nothing in this file claims the MSI installs or runs.

## What the MSI does

| Action | Detail |
|---|---|
| Files | `C:\Program Files\IDEAL\app\` (harvested from the publish folder; the server exe is authored explicitly) |
| Service | `IDEALServer`, display name « IDEAL — Serveur central », **Automatic Start**, account `NT SERVICE\IDEALServer` (virtual account, not LocalSystem, not a user) |
| Recovery | SCM restart action configured for the first three failures with a 60 s delay; failure counter reset after 1 day |
| Data directory | `C:\ProgramData\IDEAL` created with full control for SYSTEM, Administrators and `NT SERVICE\IDEALServer`. **No `Users` ACE** (see the token note below) |
| Firewall | inbound TCP 8443, **Private profile only**, created at install; failures ignored so a locked-down policy cannot break the install |
| Shortcut | Start menu → IDEAL (`Ideal.Desktop.exe`) |
| Autostart | tray registered in `HKCU\...\Run` by the desktop on first launch (spec §10.1), not by the MSI |
| Uninstall | removes program files, shortcut and service; **never** `%ProgramData%\IDEAL` |
| Repair | re-registers the service, reintroduces files and the firewall rule; data untouched |

### Deliberate deviations from spec v2 §10.1

1. **Flat application directory**, not `app\<version>\` + a `current` junction. The MSI updates the flat application directory through Windows Installer. A separate
   versioned-folder/junction rollback mechanism is not implemented; Windows Installer
   rollback is the current recovery mechanism.
2. **No install-time `--migrate`.** The database key only exists after first-run setup, so
   the service migrates at start, before it opens any port (spec §5.6 requires exactly
   that ordering).
3. **No UI sequence.** The MSI is silent/basic-UI friendly; the product's onboarding is the
   first-run setup window, which is where French copy belongs.

## First run, after the MSI

1. The service starts automatically, finds no `keyvault.bin`, and runs in **setup mode**:
   IPC only (`setup.status`, `setup.begin`, `setup.confirm`, `setup.cancel`), no HTTPS
   listener, no document access, no plaintext data key.
2. Opening IDEAL shows the setup window: owner passphrase → recovery code shown once →
   the code must be typed back. Nothing is written before that confirmation.
3. On success the vault is written (passphrase wrap, recovery wrap, DPAPI machine wrap) and
   the same process starts the real server — the service never has to be restarted.

## Known limitations / release blockers

- **Standard-user IPC token.** The install token lives in
  `%ProgramData%\IDEAL\keys\ipc.token`, which inherits the data-directory ACL: SYSTEM,
  Administrators and the service account. A desktop running as a standard user therefore
  cannot read it, so today the desktop works for the installing administrator only. The
  fix (Phase 1 follow-up) is to scope the token ACL to the owner SID captured over the
  setup pipe, and issue a per-user token. Do not "solve" it by granting `Users` read on
  the data directory: that would let any local account drive the API.
- **Virtual-account ACL ordering.** `util:PermissionEx User="NT SERVICE\IDEALServer"`
  requires the service SID to exist. The ACL component is ordered after the service
  component; if a machine still fails this step, the fallback is a deferred `icacls`
  custom action. Not verified on Windows.
- **Firewall rule at install.** Spec §10.1 says the rule is added when the owner enables
  LAN access, defaulting to Private. This MSI creates the Private rule immediately and has
  no in-app toggle yet.
- **No Authenticode signature.** The MSI is not signed with a paid code-signing certificate.
  Update assets are authenticated by an Ed25519-signed manifest before installation, but
  Windows may still show an unknown-publisher/SmartScreen warning for the MSI itself.
- **Update key setup.** Automatic update verification is disabled until the maintainer
  provisions GitHub Actions secret `IDEAL_UPDATE_SIGNING_SEED` and variable
  `IDEAL_UPDATE_PUBLIC_KEY`. Generate a pair with `dotnet run --project src/Ideal.Updater -- generate-key`;
  keep the seed private and never commit it.

## Verification checklist (must be run on Windows 11)

- [ ] `msiexec /i IDEAL-0.1.0.msi` on a clean VM; app files under `C:\Program Files\IDEAL\app`
- [ ] `sc query IDEALServer` → `RUNNING`, start type Automatic
- [ ] `%ProgramData%\IDEAL` ACL contains SYSTEM, Administrators, `NT SERVICE\IDEALServer`
      and **not** `Users`
- [ ] reboot → service running with no user logged in; `netsh advfirewall firewall show rule name="IDEAL Server (réseau local)"`
- [ ] first-run setup completes; `keys\keyvault.bin` exists, `keys\dek.bin` does not
- [ ] kill `Ideal.Server.exe` → SCM restarts it; data intact
- [ ] uninstall → program files and service gone, `%ProgramData%\IDEAL` and the database kept
- [ ] reinstall → existing library opens with the same passphrase, no re-pairing
- [ ] measured service RSS on a 4 GB VM


## Encrypted backup verification and restore

The server creates signed AES-GCM encrypted backups daily and on startup catch-up. Retention is 30 days by default. When a removable drive contains an `IDEAL-Backups` directory or a `.ideal-target` marker at its root, the scheduler copies each completed backup and verifies its SHA-256 after copying. A fixed external drive can be opted in with `IDEAL_BACKUP_EXTERNAL_PATH` pointing to an existing backup directory. External copies use the same 30-day retention.

Verify a backup without changing the live database:

```powershell
& "C:\\Program Files\\IDEAL\\app\\Ideal.Server.exe" --verify-backup "E:\\IDEAL-Backups\\ideal-YYYYMMDD-HHMMSS.idealbackup"
```

Restore is deliberately offline to avoid replacing a database while the Windows service is writing to it. Use the helper script from an elevated PowerShell session:

```powershell
powershell -ExecutionPolicy Bypass -File installer\\restore-backup.ps1 -BackupFile "E:\\IDEAL-Backups\\backup.idealbackup"
```

The script stops `IDEALServer`, verifies the backup, performs the restore with an explicit confirmation flag, and restarts the service in a `finally` block. A safety copy of the current database is created before replacement. Physical Windows service/restore validation remains required.


## Signed automatic updates

The tray checks the public GitHub release manifest every six hours. It verifies the Ed25519 signature using `update-public-key.txt` installed under Program Files, downloads the MSI, verifies its signed size and SHA-256, then invokes Windows Installer with elevation. If the trust key is absent, automatic updates are deliberately disabled rather than accepting unsigned packages.

One-time maintainer setup:

1. Run `dotnet run --project src/Ideal.Updater -- generate-key` on a trusted offline machine.
2. Store `IDEAL_UPDATE_SIGNING_SEED` as a protected GitHub Actions secret. Store `IDEAL_UPDATE_PUBLIC_KEY` as a GitHub Actions variable. Never commit the seed.
3. Run the **Publish signed IDEAL release** workflow with a semantic version. It builds the self-contained Windows MSI, embeds the public key, signs the manifest and publishes both assets.

The release workflow cannot publish signed releases until those two repository settings are provisioned. The private key is not included in the repository.


## Backup restore and update readiness

See `restore-backup.ps1` for offline restore. The tray verifies signed GitHub update manifests and MSI SHA-256 before launching Windows Installer. To enable releases, configure the GitHub Actions secret `IDEAL_UPDATE_SIGNING_SEED` and variable `IDEAL_UPDATE_PUBLIC_KEY`; the private seed must remain outside Git. The signed release workflow builds the self-contained MSI on Windows and uploads the MSI plus manifest. See `../docs/RELEASE_READINESS.md` for all physical validation blockers.


## CI build artifact

The self-contained MSI was built successfully by GitHub Actions run `47586590042` and uploaded as `ideal-windows-msi`. It is a build artifact only; run an install/repair/upgrade/uninstall test on a Windows 11 machine before general release. The artifact is unsigned with Authenticode; signed Ed25519 update manifest provisioning is separate.


## Current notification V1 artifact

The current `notification-system-v1` branch produced a self-contained Windows x64 MSI in [CI run 47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728), artifact `ideal-windows-msi` (101,019,130 bytes). Download it from the run's Artifacts section. This is a test build, not an Authenticode-signed public release. Install/repair/upgrade/uninstall and rollback still require physical Windows validation.
