# IDEAL — Testing

## Run

```bash
dotnet build Ideal.slnx
dotnet test tests/Ideal.Tests/Ideal.Tests.csproj
bash scripts/phase1-verify.sh   # end-to-end: setup, IPC, mTLS sync, backup, restore
```

Host setup (Linux): `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --install-dir "$HOME/.dotnet"`.
`scripts/phase0-verify.sh` now forwards to the Phase 1 script (the Phase 0 provisioning
interface was replaced).

Tests are serialised (`DisableTestParallelization`) because the IPC tests bind a fixed pipe name and mutate `IDEAL_DATA_DIR`.

## Current coverage (38 tests)

| File | Proves |
|---|---|
| `EncryptionAtRestTests` | file is not plain SQLite and contains no plaintext title; wrong key refused; migrations idempotent |
| `CryptoTests` | Argon2id wrap/unwrap; wrong passphrase returns null; recovery code unlocks; 5 MB streaming round-trip; tamper rejected; Ed25519 detects tampering |
| `PairingTests` | single use, normalisation, expiry, lockout after 5 attempts (correct code refused once locked) |
| `SyncTests` | rev starts at 1, `seq` increases, replay is idempotent, stale `baseRev` creates a conflict and preserves the server value, pull ordering + cursor + `hasMore`, delete tombstone, missing fields rejected |
| `BackupTests` | backup verified and restorable, no title leakage in the container, tamper refused, wrong key refused, retention pruning |
| `IpcTests` | token auth, status and document listing over the real pipe, wrong token refused, unknown method returns a code |
| `SetupTests` (new) | vault round-trips all three slots; recovery code accepted with spaces/lower case; Phase 0 two-wrap format still readable; tampering a DPAPI slot leaves the portable wraps usable; passphrase policy; machine protection required; nothing written before confirmation; wrong code and lockout; second setup refused; Phase 0 `dek.bin` adopted then deleted; setup-mode IPC serves `setup.*` and refuses data methods |

## End-to-end (`scripts/phase1-verify.sh`)

1. `--setup-status` reports `unprovisioned`.
2. Service starts in setup mode (`IDEAL_SERVER_SETUP_REQUIRED`).
3. `document.list` is refused with `E-SETUP-0001`.
4. Setup over IPC: `setup-begin` (passphrase file, 0600) → recovery code written to a 0600 file → `setup-confirm`.
5. The same process starts the real server (`IDEAL_SERVER_READY`).
6. `keys/dek.bin` is absent and `keyvault.bin` is present.
7. mTLS sync-probe: 11 assertions.
8. Encrypted backup over IPC, verified.
9. Restore into a separate directory using only the passphrase.

Off Windows, DPAPI is replaced by `IDEAL_MACHINE_KEY_FILE` (a 0600 key file) — a prototype
that exercises the vault wiring, **not** an equivalent protection. `IDEAL_SYNC_PROBE=1`
issues the provisional probe device certificate.

**Why an end-to-end script exists:** bug B-4 (provisioning wrapped a fresh random DEK)
passed all unit tests and was caught only by an end-to-end restore. The restore runs on
every release.

## Not covered here (requires real hardware)

- Windows: MSI build/install, SCM registration, reboot and logoff survival, recovery
  actions, firewall rule, data-directory ACLs, **real DPAPI**, tray autostart, toasts, RSS.
- WPF setup window and main shell at runtime.
- Android: pairing on device, exact-alarm permission flow, reboot rescheduling, background sync limits.

## Planned for later phases

FsCheck properties over merge/convergence; a sync simulator with 2–5 virtual devices and randomised disconnects; chaos tests (kill service mid-write, disk full, corrupt DB header); upgrade tests N-1 → N and N-2 → N; French string audit in CI; restore-verify on a scheduled basis (Phase 6).


## Audit 2026-12-05

La suite exécutée dans cette branche compte 52 tests : 52 réussis, 0 échec, 0 ignoré sous Linux/.NET 10. Elle inclut maintenant l’assertion que les blobs de pièces jointes sont des conteneurs AES-GCM `IDL1` et non le contenu plaintext. La migration automatique d’un ancien blob plaintext, la corruption en cours d’écriture, le manque d’espace disque, le runtime Windows/DPAPI, l’appareil Android et les notifications natives restent à couvrir.


## Couverture BlobStore ajoutée

Les tests couvrent désormais la migration lazy d’un fichier plaintext, le rejet d’un ciphertext corrompu ou tronqué, l’absence de marque finale IDL2, le nettoyage des blobs sans référence et plusieurs écritures concurrentes dédupliquées. Les tests de crash réel, disque plein et interruption de processus restent à exécuter sur environnement dédié.


Les tests de framing IDL2 couvrent également la falsification du tag final, la troncature avant/après la trame finale et les octets supplémentaires après la fin authentifiée.


La collecte d’orphelins et les opérations d’attachement sont maintenant protégées par un verrou de cycle de vie partagé, avec tests de déduplication concurrente et vérification de l’intégrité du blob conservé.
