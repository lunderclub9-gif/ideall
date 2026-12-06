# IDEAL release readiness — audit-and-foundation

Last reviewed: 2026-12-06  
Branch: `audit-and-foundation`  
No merge to `main` has been performed.

## Implemented and CI-verified

- Employees, Projects and Construction Sites.
- Contracts with unique automatic numbering, client/project/site relationships, encrypted attachments, preview and Windows printing.
- Quotations/invoices, HT/TVA/TTC, configurable tax rate, line items, partial payments and balances.
- Vehicle/equipment lifecycle, assignments, maintenance/insurance/inspection dates, expenses and encrypted documents.
- Calendar agenda, persistent notifications, business deadline generation and Windows tray balloon alerts.
- Server backup verification and offline restore CLI/script; automatic encrypted backup copies to removable USB drives and opted-in fixed external disks, with SHA-256 verification and retention.
- Android offline-first companion: SQLCipher Room store, Android Keystore protected credentials, fingerprint-pinned one-time pairing, mutual-TLS sync, paginated pull, WorkManager scheduling and conflict-preserving local behavior.
- Signed update manifest verification, background update check and verified MSI installation path; Windows MSI release workflow.

Latest confirmed .NET CI at commit `084a4981c8d12473b9321cd37cc99f8c1dab2c39`: **85/85 tests passed**, build passed, Phase 1 verification passed and source localization check passed. GitHub Actions run `47586590042` completed successfully: .NET build and 85/85 tests, Android debug APK compilation, and self-contained WiX MSI compilation all passed. Artifacts `ideal-windows-msi` (100,969,644 bytes) and `ideal-companion-debug-apk` (15,035,834 bytes) are available in the run's Artifacts section.

## Release blockers / physical validation

1. **Windows 11 installer execution:** WiX MSI build, clean install, repair, uninstall, service recovery, firewall behavior and UAC elevation must be run on a real Windows 11 VM/PC. CI does not prove MSI runtime behavior.
2. **Standard-user IPC access:** current IPC token ACL is scoped to SYSTEM, Administrators and service SID; standard Windows users cannot read it. Must be redesigned with per-owner SID token permissions before general release. Do not grant Users access to the data directory.
3. **Android device validation:** pair over local Wi-Fi, verify mDNS hostname/certificate SAN, check certificate rotation, offline queueing, process death, WorkManager scheduling and Android 16 behavior on a physical device.
4. **Android feature scope:** current companion MVP supports the document catalogue only. It does not yet expose full employee/project/contract/invoice/fleet/calendar CRUD or attachment/photo capture.
5. **Sync conflicts:** local unresolved edits are preserved and conflict counts are visible, but conflict resolution (keep local / accept server / merge) is not yet implemented.
6. **Backup restore:** restore is intentionally offline. Run `installer/restore-backup.ps1` on Windows with a verified backup and confirm the service restart and safety copy. No online restore is allowed while the service writes to the database.
7. **Update signing setup:** generate an Ed25519 key with `dotnet run --project src/Ideal.Updater -- generate-key`. The repository owner must set GitHub Actions secret `IDEAL_UPDATE_SIGNING_SEED` and variable `IDEAL_UPDATE_PUBLIC_KEY`. Until configured, the tray deliberately disables update installation. Never commit the seed.
8. **MSI code signing:** the MSI is not Authenticode-signed because a paid certificate is intentionally avoided. Ed25519 protects the release manifest/package integrity, but SmartScreen may still show an unknown-publisher warning.
9. **Release pipeline:** run the signed Windows release workflow after the signing settings exist. Validate the produced MSI, installed public key file, update check, UAC and rollback on Windows.
10. **Print/PDF layouts:** Windows PrintDialog and Microsoft Print to PDF are used; final invoice/quotation layouts need accountant/legal review for the company's exact Algerian tax regime. The app's configurable TVA rate is not legal advice.
11. **External backup media:** automated USB copy is best-effort; verify at least one real removable drive, a full drive, disconnect during copy, and restoration from the external copy.
12. **Calendar scheduler:** the tray refreshes business deadlines hourly while running; if the tray is not running, the next WPF calendar open refreshes deadlines. Native Windows toast delivery is currently via NotifyIcon balloon alerts.

## Architecture decisions

- No paid update hosting, synchronization service or backup provider is required. GitHub Releases/Actions are used for signed release distribution; the private signing seed stays outside the repository.
- Server database remains local-first; Android communicates only through authenticated mutual TLS after one-time pairing.
- Restore requires stopping the Windows service to avoid database replacement while writes are active.
- The MSI is self-contained for win-x64 and bundles the .NET runtime; WiX packaging itself must run on Windows.


## CI artifacts

Successful run: https://github.com/lunderclub9-gif/ideall/actions/runs/47586590042

- `ideal-windows-msi`: self-contained Windows x64 MSI, 100,969,644 bytes.
- `ideal-companion-debug-apk`: Android debug APK, 15,035,834 bytes.

These are build artifacts, not evidence of a successful real-machine install, restore, update, or Android pairing test.


## Notification V1 branch verification

The current V1 branch has its own successful full CI package run: [47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728). It passed .NET build and 109 tests, Phase 1, localization, Android debug APK build/upload and Windows self-contained MSI build/upload. Artifacts are `ideal-windows-msi` (101,019,130 bytes) and `ideal-companion-debug-apk` (15,036,981 bytes). This does not replace physical installation, pairing, native notification or restore testing.
