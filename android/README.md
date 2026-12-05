# IDEAL Companion (Android)

Kotlin + Jetpack Compose + Room + SQLCipher. Sync client implements opId
idempotency, server-assigned seq, per-record rev, and conflict rows.

Build requires Android SDK 34, JDK 17, and the Gradle wrapper (not checked in).
SQLCipher key is derived from the user passphrase via Argon2id (see server).

**Not built/verified in this repo's CI** — Android SDK is not available on the
Linux build host. Validate locally with `./gradlew assembleDebug`.