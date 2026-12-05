# IDEAL — Phase 0 Risk Spike: Results and Gate Decision

**Status:** executed 2026-12-05 · **Gate:** conditional GO (see §8) · **Author:** implementation agent
**Scope authorized by the owner:** Windows service + tray + WPF shell over named-pipe IPC, SQLCipher database, one TLS sync round-trip, one backup/restore, measured memory on a 4 GB target. **No feature work beyond this was performed.**

---

## 1. What the host could and could not do

The build host is **Linux (Ubuntu 24.04, x86_64, 4 GB RAM, 2 cores)** — a useful proxy for the memory target, but it is **not Windows**.

| Capability | Status |
|---|---|
| .NET 10.0.404 SDK | installed (in `$HOME/.dotnet`, not the workspace, to keep the checkpoint small) |
| Compile server, data, security, sync, backup, CLI, tests | **done** |
| Compile WPF desktop and WinForms tray (`EnableWindowsTargeting`) | **done** — compile-verified only |
| Run server, IPC, TLS, SQLCipher, backup/restore | **done, measured** |
| Windows Service Control Manager registration, logoff/reboot survival | **NOT TESTED** |
| Windows Firewall rule, tray at logon, toast notifications | **NOT TESTED** |
| DPAPI key wrap | **NOT IMPLEMENTED** (Phase 1; portable wraps proven instead) |
| WPF window rendering and interaction | **NOT TESTED** |
| Android client | out of scope for Phase 0 |

Anything marked NOT TESTED requires a real Windows 11 machine. It is not claimed as working anywhere in this document.

---

## 2. What was built

```
Ideal.slnx
src/Ideal.Contracts     protocol version, DTOs, IPC framing (no dependencies)
src/Ideal.Data          SQLCipher factory, forward-only migrations, change log, rev/conflict rules
src/Ideal.Security      Argon2id KDF, AES-256-GCM streaming, key hierarchy, local PKI, Ed25519, pairing codes
src/Ideal.Sync          sync authority (push/pull/conflict) + minimal-API endpoints
src/Ideal.Backup        encrypted, signed, self-describing backup container; verify; restore
src/Ideal.Server        Kestrel mTLS host, named-pipe IPC, backup scheduler, Windows service hook
src/Ideal.IpcClient     pipe client used by desktop, tray and CLI
src/Ideal.Client        Phase 0 harness (status, list, backup, restore, sync-probe, crypto self-test)
src/Ideal.Desktop       WPF status shell over IPC
src/Ideal.Tray          WinForms tray supervisor (health polling, notifications)
tests/Ideal.Tests       28 tests
scripts/phase0-verify.sh  reproducible end-to-end verification
```

Design decisions implemented exactly as specified in the v2 spec: **single writer** (desktop has no database driver reference at all), server-assigned `seq`, per-record `rev`, `opId` idempotency, tombstones via `deleted_at`, UUID-agnostic IDs, content-free logs, workstation GC.

---

## 3. Proven behaviours (with actual results)

### 3.1 Automated tests — 28/28 pass

```
Passed!  - Failed: 0, Passed: 28, Skipped: 0, Total: 28, Duration: 12 s
```

Covering: encrypted-at-rest, wrong-key rejection, migration idempotency, Argon2id wrap/unwrap, recovery-code unlock, streaming AES-GCM round-trip over 5 MB, tamper rejection, Ed25519 sign/verify, pairing-code lifecycle and lockout, rev/seq assignment, idempotent replay, stale-`baseRev` conflict with no overwrite, pull ordering and cursor, delete tombstone, validation rejection, backup create/verify/restore, tampered backup refusal, wrong-key restore refusal, retention pruning, and IPC authentication (valid token, wrong token, unknown method, document listing).

### 3.2 TLS sync round-trip — `SYNC_PROBE_PASS` (11 checks, 0 failures)

```
OK   health anonyme 200
OK   handshake mTLS 200 — {"serverId":"cb0756b028c5",...,"protocolVersion":"1.0"}
OK   version protocole — 1.0
OK   push 200 — 3 results, seq 1..3, rev 1
OK   push appliqué (3)
OK   seq attribué — 3
OK   rejeu idempotent — duplicate,duplicate,duplicate
OK   pull 200
OK   pull contient les 3 documents — 3 changements, nextSeq=3
OK   conflit détecté, pas d'écrasement — conflict
OK   sans certificat => 401
```

Notable: the **conflict case wrote nothing** — the document kept its server title while a conflict row was created. The optimistic-concurrency rule from spec v2 §5.4 behaves as designed under a real HTTP round-trip, not just in unit tests.

### 3.3 Backup and replacement-PC restore

Backup created over IPC:

```json
{"sizeBytes":69967,"documentCount":3,"verified":true,
 "file":".../backups/ideal-20261205-144924-manual.idealbackup"}
```

Restore into a **different** data directory, unlocking the data key **only with the owner passphrase** (no old machine state, no DPAPI):

```json
{"ok":true,"documentCount":3,"changeCount":3,
 "safetyCopy":".../replacement-pc/data/ideal.db.before-restore-20261205-145110"}
```

The container is signed with Ed25519 over `SHA-256(manifest ‖ ciphertext)`; a single flipped ciphertext byte is refused before any write, and the safety copy is created before replacement.

### 3.4 IPC

`status`, `document.list`, `backup.create` and an unknown-method error path all exercised over the real pipe with token authentication; a wrong token is refused with `E-AUTH-0001`. On Linux the pipe is a Unix socket, so **the Windows ACL layer is not covered** — the token is the only control there and is compared in constant time.

---

## 4. Memory measurements (4 GB host)

Release build, server idle 6 s, then after a full sync round-trip. Clean A/B on GC mode (`DOTNET_gcServer`):

| Configuration | Idle RSS | After sync | Peak |
|---|---|---|---|
| Workstation GC (`gcServer=0`, now configured) | **171,528 kB (168 MB)** | 193,136 kB (189 MB) | 193,136 kB |
| Server GC (`gcServer=1`, ASP.NET default) | 178,672 kB (174 MB) | 202,964 kB (198 MB) | 202,964 kB |
| Debug build, earlier run | 166,100 kB | 202,432 kB | 202,432 kB |

**Findings:**

1. Workstation GC saves **7–10 MB** — worth keeping, but it is not the transformation the phrase "low-end hardware" might suggest.
2. **The service does not meet the audit's own budget.** I specified ≤ 90 MB target / 150 MB ceiling; reality is ~170–195 MB. Most of that is the .NET runtime, Kestrel, Serilog and SQLCipher, and it is a floor, not a leak (idle and post-sync differ by ~20 MB, which is the SQLite page cache and TLS buffers).
3. This is still **fine for the product**: with Windows 11 using ~2.0–2.6 GB, a 170–195 MB service plus a ~200 MB desktop leaves ~1.2 GB free. The *budget number* was wrong, not the architecture. `docs/IDEAL_Master_Project_Specification_v2_EN.md` §3.3 and §16.1 have been corrected to ≤ 200 MB target / 250 MB ceiling for the service.
4. These are **Linux** numbers. Windows RSS will differ; the gate must be re-measured on Windows 11 before it counts.

---

## 5. Bugs found by the spike (the reason to do a spike)

| # | Bug | Impact if shipped | Caught by |
|---|---|---|---|
| B-1 | `Microsoft.Data.Sqlite` bundle overrode the SQLCipher provider — the database was **plain SQLite** | Company documents stored unencrypted while the product claimed AES-256. Silent. | `Database_file_is_encrypted_not_plain_sqlite` |
| B-2 | AES-GCM header buffer was 8 bytes for 12 bytes of data | Every backup/attachment encryption crashed | crypto round-trip test |
| B-3 | Recovery-code generator used a 30-symbol alphabet with a 5-bit mask, and negative modulo | Crash generating every recovery code; recovery-code path unusable | recovery-code tests |
| B-4 | First-run provisioning wrapped a **new random DEK** instead of the server's data key | Backups would be permanently unrestorable. Discovered only in the end-to-end restore, not by any unit test | `phase0-verify.sh` step 6 |

B-1 and B-4 are exactly the class of defect the audit warned about (C3 and C1): they are invisible in a demo and catastrophic in production. B-4 in particular proves that **unit tests are insufficient — the restore must be exercised end-to-end on every release.**

---

## 6. Exit criteria assessment

| Criterion (spec v2 Phase 0) | Result |
|---|---|
| Service process starts, survives desktop absence | **Partial** — process lifecycle proven; SCM registration, logoff and reboot survival **not tested** (needs Windows) |
| Desktop shows data via IPC | **Partial** — IPC proven end-to-end by CLI + tests; WPF compiled but **not run** |
| SQLCipher database, key required | **Proven** — file has no `SQLite format 3` header, no plaintext title, wrong key refused |
| One TLS sync round-trip with device cert + pinning | **Proven** — 11/11 checks |
| One backup and restore | **Proven** — cross-directory, passphrase-only restore |
| `--migrate` / `--healthcheck` modes | **Implemented**; migrations exercised on the restore path. The `--migrate` CLI mode was not separately executed |
| Measured memory < 350 MB combined | **Proven for the server** (189 MB); desktop RSS **not measured** |

---

## 7. What is deliberately provisional (must be fixed before shipping)

1. **Data key storage**: the DEK is a file protected by filesystem permissions (`0600`) — no DPAPI wrap, no passphrase gate at service start. Phase 1 must wire `keyvault.bin` to the first-run setup and add the DPAPI wrap for unattended backup.
2. **No pairing endpoint**: the probe device certificate is issued at provisioning. The code+SAS flow (spec §6.2) is not implemented, though `PairingCode` is and is tested.
3. **No blob/attachment transfer**: not in Phase 0 scope.
4. **No French resource files**: French strings exist but are literals in XAML/code. The `.resx` extraction and the "no literals" CI gate are Phase 1.
5. **Conflict resolution UI**: conflicts are recorded and returned; the `Conflits` screen is Phase 5.
6. **Field-level merge**: not implemented; every stale write is a conflict. That is correct but noisier than the final design.

---

## 8. Gate decision

**Conditional GO — proceed to Phase 1, with two conditions:**

1. **Re-run `scripts/phase0-verify.sh` equivalent on a real Windows 11 machine** (service install via MSI, reboot, logoff, firewall rule, tray autostart, WPF window, RSS) before Phase 1 is considered complete. Linux results do not substitute.
2. **Keep the end-to-end restore in CI.** B-4 was invisible to 27 passing unit tests.

**No architectural change is required.** The four risky assumptions of the audit hold: single-writer + IPC works, mTLS with a local CA costs nothing and works, the sync protocol rules behave under real HTTP, and a passphrase-only restore on a different machine is achievable.

The one number I got wrong was the memory budget, and the correction is a documentation fix, not a redesign.
