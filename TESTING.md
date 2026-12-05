# IDEAL — Testing

## Run

```bash
dotnet build Ideal.slnx
dotnet test tests/Ideal.Tests/Ideal.Tests.csproj
bash scripts/phase0-verify.sh        # end-to-end: IPC, mTLS sync, backup, restore, memory
```

Host setup (Linux): `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --install-dir "$HOME/.dotnet"`.

Tests are serialised (`DisableTestParallelization`) because the IPC tests bind a fixed pipe name and mutate `IDEAL_DATA_DIR`.

## Current coverage (28 tests)

| File | Proves |
|---|---|
| `EncryptionAtRestTests` | file is not plain SQLite and contains no plaintext title; wrong key refused; migrations idempotent |
| `CryptoTests` | Argon2id wrap/unwrap; wrong passphrase returns null; recovery code unlocks; 5 MB streaming round-trip; tamper rejected; Ed25519 detects tampering |
| `PairingTests` | single use, normalisation, expiry, lockout after 5 attempts (correct code refused once locked) |
| `SyncTests` | rev starts at 1, `seq` increases, replay is idempotent, stale `baseRev` creates a conflict and preserves the server value, pull ordering + cursor + `hasMore`, delete tombstone, missing fields rejected |
| `BackupTests` | backup verified and restorable, no title leakage in the container, tamper refused, wrong key refused, retention pruning |
| `IpcTests` | token auth, status and document listing over the real pipe, wrong token refused, unknown method returns a code |

## End-to-end (`scripts/phase0-verify.sh`)

Provision → start server → IPC status → mTLS sync-probe (11 assertions) → backup over IPC → restore into a separate data directory with passphrase only → memory read → shutdown.

**Why this script exists:** bug B-4 (provisioning wrapped a fresh random DEK) passed all 27 unit tests and was only caught by the end-to-end restore. The restore must be exercised on every release.

## Not covered here (requires real hardware)

- Windows: MSI install, SCM service registration, reboot and logoff survival, recovery actions, firewall rule, tray autostart, toast notifications, DPAPI, actual RSS.
- WPF and tray runtime behaviour.
- Android: pairing on device, exact-alarm permission flow, reboot rescheduling, background sync limits.

## Planned for later phases

FsCheck properties over merge/convergence; a sync simulator with 2–5 virtual devices and randomised disconnects; chaos tests (kill service mid-write, disk full, corrupt DB header); upgrade tests N-1 → N and N-2 → N; French string audit in CI.
