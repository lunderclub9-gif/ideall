# IDEAL Companion (Android)

Kotlin + Jetpack Compose + Room + SQLCipher. Sync client implements opId
idempotency, server-assigned seq, per-record rev, and conflict rows.

## Validation (once an Android SDK is available)

1. Install Android Studio / SDK 34, JDK 17.
2. `cd android && ./gradlew assembleDebug` (add the Gradle wrapper first:
   `gradle wrapper --gradle-version 8.7`).
3. Run on an emulator/device. Point `baseUrl` at a running IDEAL server
   (use the probe device certificate issued with `IDEAL_SYNC_PROBE=1`).
4. Create a document on Android → enqueue → `pushPending()` → verify the
   server assigns a `seq` and the local `sync_op` row becomes `applied`.
5. Re-run `pushPending()` with the same opId → expect `duplicate` (idempotency).
6. Edit the same document on the server, then `pullSince(lastSeq)` → expect
   the local row to update to the server's rev.
7. Concurrent edits (baseRev stale) → expect `conflict` status and a
   conflict payload; the row is NOT silently overwritten.
8. SQLCipher: open `ideal.db` with the wrong passphrase → expect failure.

Server endpoints used: `POST /v1/sync/push`, `GET /v1/sync/changes?since=`,
`POST /v1/sync/handshake`. Device auth is the mTLS client certificate.

**Not built/verified in this repo's CI** — Android SDK is not available on the
Linux build host.