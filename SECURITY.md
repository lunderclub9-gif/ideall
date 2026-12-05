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

## Key hierarchy (spec v2 §7.2) — implemented

```
owner passphrase ──Argon2id──► KEK  ──► wraps DEK   (portable: any PC)
recovery code    ──Argon2id──► KEK2 ──► wraps DEK   (printed once, last resort)
DPAPI (machine)                  ──► wraps DEK   (unattended daily backups)
DEK ──► AES-256-GCM for every blob, snapshot and manifest
```

Stored in `keys/keyvault.bin` (version 2, named slots) plus `keys/update-signing.key` and
`keys/update-signing.pub`. The file is written atomically (write-then-rename) and each
slot is an independent wrap, so a damaged DPAPI slot does not touch the portable wraps.

- **First run**: the service runs in setup mode until the owner chooses a passphrase and
  types the recovery code back. Nothing is persisted before that confirmation.
- **Unattended start**: the DEK is unwrapped with the machine protector (DPAPI on Windows).
  Off Windows (CI) a 0600 key file stands in and is **not** an equivalent protection.
- **Legacy adoption**: a Phase 0 `dek.bin` is adopted as the DEK, then deleted once wrapped.
- **Phase 0 vaults** (two length-prefixed wraps) are still readable.
- The passphrase can be changed later by re-wrapping the DEK; the library is never re-encrypted.

Proven: a backup restores into a **different directory using only the passphrase**, with no
machine-bound state.

## Enforced rules

- The data key is passed as a hex literal to `PRAGMA key` on an exclusive connection; it never appears in a connection string, log line or command-line argument.
- Database encryption is *tested*, not assumed: the file must not start with `SQLite format 3` and must not contain document titles (test B-1 exists because this silently failed once).
- Stale writes are never applied; they become `conflict` rows (tested).
- Device identity comes from the client certificate, never from the request body.
- Chunk reordering or truncation in encrypted streams fails authentication (index-bound AAD).
- Backup containers are verified *before* any decryption or write; a safety copy precedes replacement.
- No telemetry, no analytics, no phone-home. The only outbound request the product will make is the update check (Phase 7), disclosed with an on/off switch.

## Known gaps (Phase 1)

- **IPC token ACL**: the token sits in `%ProgramData%\IDEAL\keys\ipc.token` and inherits an
  ACL that excludes `BUILTIN\Users`, so only the installing administrator can drive the
  API today. Standard-user support needs an owner-SID-scoped token captured over the
  setup pipe. Do not "fix" this by granting `Users` read on the data directory.
- Real DPAPI unwrap, service-SID ACL resolution and SCM recovery are untested: Linux host.
- Pairing is still the provisional probe certificate, not the SAS flow.

## Honest limits

- A local administrator, or malware running as the service account, can read the data while IDEAL runs. At-rest encryption protects against stolen hardware and stolen backups, not a live privileged attacker.
- Revocation cannot erase data already on an offline phone.
- An unsigned Windows installer will still trigger SmartScreen warnings even though updates are Ed25519-verified (decision D-06).
- If all three wraps are lost, the data is unrecoverable. Stated in French during onboarding.

## Repository hygiene

The repository is public. Never commit: `keys/`, `*.pfx`, `*.token`, `*.idealbackup`, signing keys, recovery codes, real customer data. `.gitignore` covers these; GitHub secret scanning and push protection are enabled.


## Audit 2026-12-05 — pièces jointes

`BlobStore` utilise désormais la DEK de 32 octets et `AesGcmStreamCipher` pour chaque fichier de pièce jointe. Les écritures sont atomiques, les anciens fichiers plaintext sont lus uniquement pour migration après vérification de leur hash, et chaque lecture vérifie l’identité SHA-256 du contenu déchiffré. Cette garantie est couverte par les tests Linux ; elle n’est pas encore validée par un test Windows de crash/interruption ou par un scénario de restauration complet sur machine de remplacement.


## Flux IDL2 et intégrité finale

Les nouveaux flux chiffrés utilisent `IDL2` et une marque de fin explicite. La lecture rejette un flux manquant de cette marque, y compris lorsqu’il est tronqué exactement après un chunk complet. Les flux `IDL1` historiques restent lisibles. Les fichiers existants dont l’authentification ou le hash échoue sont refusés et ne sont jamais réutilisés par déduplication.


## Authentification de fin de flux

Le format IDL2 termine chaque flux par une trame de longueur nulle accompagnée d’un tag AES-GCM authentifié avec un compteur et une AAD distincts. Une trame absente, modifiée, dupliquée ou suivie d’octets supplémentaires est rejetée. Le format IDL1 reste accepté uniquement en lecture pour les données historiques.


## Cycle de vie blob et collecte concurrente

Le cycle création → référence d’attachement → suppression → collecte est sérialisé dans le processus serveur. La collecte supprime d’abord les lignes SQL après contrôle `NOT EXISTS`, puis les fichiers ; le verrou partagé empêche qu’un `Store` ou un `AttachmentService` recrée/référence un fichier entre ces deux étapes.
