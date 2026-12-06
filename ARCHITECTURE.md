# IDEAL — Architecture (implemented state)

Normative detail lives in `docs/IDEAL_Master_Project_Specification_v2_EN.md`. This file describes what the code actually does today.

## Processes

```
IDEAL.Server  (Kestrel + IPC + scheduler)   — owns the database and blobs, only writer
IDEAL.Desktop (WPF)                         — IPC client only, no database reference
IDEAL.Tray    (WinForms)                    — health polling, user-session notifications
IDEAL.Client  (CLI)                         — Phase 0 harness + Phase 1 setup commands
IDEAL.Updater                               — planned (Phase 7)
```

## Layers

```
Ideal.Contracts  protocol version, DTOs, 4-byte length-prefixed JSON framing (zero deps)
Ideal.Data       SQLCipher factory, migrations, change log, rev/conflict rules, document queries
Ideal.Security   Argon2id, AES-256-GCM streaming, key hierarchy, local PKI, Ed25519, pairing codes
Ideal.Sync       sync authority + /v1 endpoints + device certificate authentication
Ideal.Backup     backup container, verify, restore, retention
Ideal.Server     host wiring, IPC dispatch, setup mode, backup scheduler, service/CLI modes
Ideal.IpcClient  pipe client (desktop, tray, CLI)
```

Dependency direction is one-way: `Server → {Sync, Backup} → Data → Contracts`; `Security → Contracts`. The desktop references only `Contracts` and `IpcClient`, which is what mechanically enforces the single-writer rule.

## Server modes

- **Setup mode** (no `keyvault.bin`): IPC only. Methods `setup.status`, `setup.begin`, `setup.confirm`, `setup.cancel`, plus `status`. No HTTPS listener, no document access, no plaintext key. The host switches to normal mode **in the same process** once `setup.confirm` succeeds.
- **Normal mode**: Kestrel mTLS + IPC + backup scheduler; data key obtained by unwrapping the vault with the machine protector.

## Key material on disk

- `keys/keyvault.bin` (version 2, named slots, atomic write) — passphrase, recovery and machine wraps.
- `keys/update-signing.key` / `update-signing.pub` — Ed25519 seed and public key.
- `keys/ipc.token` — install-time IPC secret.
- `keys/pki/` — local CA and server certificate.
- `keys/server-id.txt` — stable server id.
- Phase 0 `keys/dek.bin` is adopted as the DEK then deleted.

## Data flow

- **Local change (desktop):** desktop → IPC `document.create` → `DocumentService` writes the row, appends `change_log` with a new `seq`, sets the record's `seq`, commits.
- **Remote change (Android):** `POST /v1/sync/push` (mTLS) → certificate validated against the local CA → device id taken from the certificate (never from the body) → per-op `opId` duplicate check → `baseRev` comparison → apply or record `conflict`.
- **Pull:** `GET /v1/sync/changes?since=<seq>` returns ordered changes; the device persists `nextSeq` as its cursor.
- **Backup:** snapshot (`VACUUM INTO`, falling back to checkpointed copy) → AES-256-GCM → Ed25519 over `SHA-256(manifest ‖ ciphertext)` → `.idealbackup`.
- **Restore:** verify signature → decrypt with the passphrase-unwrapped DEK → prove the snapshot opens → count rows → keep a safety copy → replace → reopen and verify.
- **First-run setup:** `setup.begin` (passphrase policy, generate recovery code, hold wraps in memory) → `setup.confirm` (recovery code typed back) → write vault + signing key → `Provisioned` → normal mode.

## Security boundaries

| Boundary | Control |
|---|---|
| LAN/WAN → data endpoints | mTLS, device certificate signed by the local CA, server cert pinned by SHA-256 |
| `/v1/health` | anonymous by design, no data |
| Local process → server | named-pipe token (constant-time), Windows ACL (Phase 1, least privilege) |
| Unprovisioned install | setup-mode IPC only; no HTTPS, no documents, no key |
| Disk at rest | SQLCipher AES-256 + AES-256-GCM blobs; key only via the vault |
| Backup file | AES-256-GCM + Ed25519 signature + Argon2id-wrapped DEK |
| Update artifacts | Ed25519-signed manifest with the public key compiled in (Phase 7) |

## Deliberate Phase 0/1 shortcuts (do not ship)

- IPC token scope is not yet owner-SID limited.
- Device certificates come from `--provision` / `IDEAL_SYNC_PROBE=1`, not the pairing flow.
- French strings are literals; no `.resx`.
- No blob storage, no conflict UI, no field-level merge.
- Installer is unsigned; flat `app\` directory until the Phase 7 updater.


## Audit 2026-12-05 — frontière des pièces jointes

Les blobs sont stockés sous forme de fichiers content-addressed dont le nom est le SHA-256 du plaintext, mais dont le contenu est un flux AES-256-GCM `IDL1` chiffré avec la DEK. `BlobStore` reçoit explicitement la clé et ne doit jamais être construit sans elle. La couche WPF actuelle reste un shell d’état/sauvegarde ; les modules documentaires doivent être ajoutés au-dessus de l’IPC existant sans donner à l’UI un accès direct à la base.


## Desktop WPF — premier module fonctionnel

`Ideal.Desktop` utilise exclusivement `Ideal.IpcClient` pour le dashboard et les opérations documentaires. Les méthodes IPC `document.list`, `document.create`, `document.update` et `document.delete` délèguent au `DocumentService` côté serveur ; le desktop ne référence toujours pas `Ideal.Data`.
