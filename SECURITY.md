# IDEAL — Security Notes (implemented state)

## Cryptographic choices

| Purpose | Primitive | Implementation |
|---|---|---|
| Database at rest | AES-256 (SQLCipher 4) | `Ideal.Data.DatabaseFactory` |
| Blobs / snapshots / backups | AES-256-GCM, 64 KB chunks, index-bound AAD | `Ideal.Security.AesGcmStreamCipher` |
| Passphrase → KEK | Argon2id, m=64 MiB, t=3, p=4, 16-byte salt | `Ideal.Security.Argon2Kdf` (Konscious) |
| Key wrapping | AES-256-GCM | `Ideal.Security.WrappedKey` |
| Update/backup signatures | Ed25519 | `Ideal.Security.Ed25519Signer` (NSec) |
| Transport | TLS 1.3, ECDSA P-384 server cert, P-256 device certs, mTLS | `Ideal.Security.LocalPki` + Kestrel |
| Server identity pinning | SHA-256 of the server certificate | client validation callback |
| Pairing code | 9 chars, 32-symbol alphabet, SHA-256 salted hash, constant-time compare | `Ideal.Security.PairingCode` |
| Local IPC | 32-byte random install token, constant-time compare | `Ideal.Server.IpcServer` |

## Key hierarchy (spec v2 §7.2)

```
owner passphrase ──Argon2id──► KEK  ──► wraps DEK   (portable: works on any PC)
recovery code    ──Argon2id──► KEK2 ──► wraps DEK   (printed once, last resort)
DPAPI (Phase 1)                    ──► wraps DEK   (unattended daily backups)
DEK ──► AES-256-GCM for every blob, snapshot and manifest
```

Proven in Phase 0: a backup restores into a **different directory using only the passphrase**, with no machine-bound state. Not yet implemented: the DPAPI wrap and the passphrase gate at service start — the data key is currently a `0600` file (`keys/dek.bin`).

## Enforced rules

- The data key is passed as a hex literal to `PRAGMA key` on an exclusive connection; it never appears in a connection string, log line or command-line argument.
- Database encryption is *tested*, not assumed: the file must not start with `SQLite format 3` and must not contain document titles (test B-1 exists because this silently failed once).
- Stale writes are never applied; they become `conflict` rows (tested).
- Device identity comes from the client certificate, never from the request body.
- Chunk reordering or truncation in encrypted streams fails authentication (index-bound AAD).
- Backup containers are verified *before* any decryption or write; a safety copy precedes replacement.
- No telemetry, no analytics, no phone-home. The only outbound request the product will make is the update check (Phase 7), disclosed with an on/off switch.

## Honest limits

- A local administrator, or malware running as the service account, can read the data while IDEAL runs. At-rest encryption protects against stolen hardware and stolen backups, not a live privileged attacker.
- Revocation cannot erase data already on an offline phone.
- An unsigned Windows installer will still trigger SmartScreen warnings even though updates are Ed25519-verified (decision D-06).

## Repository hygiene

The repository is public. Never commit: `keys/`, `*.pfx`, `*.token`, `*.idealbackup`, signing keys, recovery codes, real customer data. `.gitignore` covers these; GitHub secret scanning and push protection are enabled.
