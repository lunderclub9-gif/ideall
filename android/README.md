# IDEAL Companion (Android)

The companion is an offline-first Android application. Local documents and the outgoing sync queue are stored in a SQLCipher-encrypted Room database. The database passphrase and paired device credentials are protected with a non-exportable AES-GCM key in Android Keystore.

## Build

The CI workflow builds the debug APK with Gradle 8.7, JDK 17 and Android SDK 34:

```bash
cd android
gradle :app:assembleDebug
```

The APK is produced at `app/build/outputs/apk/debug/app-debug.apk`. The CI job uploads it as the `ideal-companion-debug-apk` artifact.

## Pairing

1. Install and start IDEAL on the Windows PC.
2. Open **Appairer Android** in the desktop application.
3. Copy the session ID, one-time pairing code, SAS, server host/port and TLS SHA-256 fingerprint.
4. In IDEAL Companion, open **Appairer** and enter those values.
5. The Android client pins the server leaf certificate to the fingerprint before sending the one-time code/SAS. The server returns a device PFX and its local CA certificate.
6. The PFX and CA certificate are encrypted in app-private preferences using Android Keystore. All later sync calls use mutual TLS and the server CA trust anchor.

The pairing endpoint is a one-time, code/SAS protected HTTPS endpoint. The ordinary sync endpoints continue to require the device certificate.

## Current functionality

- Offline-first local document list and creation.
- Durable Room outbox for document create operations.
- SQLCipher database encryption with a Keystore-protected passphrase.
- TLS-pinned initial pairing and mutual-TLS sync after pairing.
- Paginated pull, push idempotency via operation IDs, periodic WorkManager sync (15-minute minimum interval).
- Local unresolved operations are not overwritten by remote pull; server-reported conflicts are counted separately.

## Known gaps

- The Android MVP currently manages the companion document catalogue only; it is not yet a full mobile version of every ERP module.
- Conflict resolution UI (choose local/server/merge) is not implemented yet; unresolved local edits are preserved and surfaced as a count.
- The current Android app has no document/photo attachment capture workflow.
- Background sync is best-effort and depends on Android battery/network scheduling.
- Physical Android 16 device validation, local Wi-Fi/mDNS discovery, certificate rotation, process-death and offline/online transition testing remain required.


## CI build artifact

The GitHub Actions job `Android companion build` compiles `app:assembleDebug` and uploads the APK as `ideal-companion-debug-apk`. Download it from the successful workflow run's Artifacts section. This artifact is a debug build, not a signed Play Store release.


## Verified CI artifact

GitHub Actions run `47586590042` successfully compiled and uploaded `ideal-companion-debug-apk` (15,035,834 bytes). This is a debug APK for controlled testing, not a signed Play Store package. Test pairing and sync on a real Android device before relying on it.


## Current notification V1 artifact

The current `notification-system-v1` branch produced `ideal-companion-debug-apk` (15,036,981 bytes) in [CI run 47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728). Download it from the run's Artifacts section. This is a debug APK, not a signed Play Store release. Pairing and synchronization must be tested on a real Android device before relying on it.
