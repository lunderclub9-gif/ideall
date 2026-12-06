# IDEAL — Project Status

**Last updated:** 2026-12-05
**Working branch:** `audit-and-foundation`
**Baseline:** `1a04d44`
**Current focus:** repository audit and security foundation

## Verified in this session

- Repository, projects, dependencies, migrations, tests, installer sources and Git history inspected.
- .NET 10 restore and solution build pass on Linux: 0 warnings, 0 errors.
- 52 automated tests pass on Linux.
- Attachment blobs no longer use plaintext storage in the working branch: AES-256-GCM chunked encryption, atomic writes, plaintext hash verification and lazy migration of legacy plaintext files were added.
- Attachment tests now assert the encrypted `IDL1` container and explicit key usage.

## Current status by area

| Area | Status | Notes |
|---|---|---|
| Database/migrations | DONE/PARTIAL | Versioned migrations exist and pass current tests; destructive rollback/chaos testing remains. |
| At-rest database encryption | DONE | SQLCipher path and tests exist; Windows DPAPI runtime remains unverified. |
| Attachment encryption | DONE in branch | See `AUDIT_REPORT.md`; Windows/large-file/crash tests remain. |
| Backup/restore | PARTIAL | Encrypted signed incremental backups and restore verification exist; clean Windows/replacement-machine restore unverified. |
| IPC | PARTIAL | Token authentication and setup surface tested on Linux; Windows ACL/SID and standard user remain unverified. |
| Sync | PARTIAL | Core push/pull/idempotence/conflict refusal exist; attachment transfer and complete conflict UX remain. |
| Windows desktop | PARTIAL | Current WPF shell is primarily server status/backup, not the required full document app. |
| Android | PARTIAL | Scaffold and data/sync dependencies exist; device runtime workflow not verified. |
| Business modules | PARTIAL | Clients/suppliers have basic CRUD; Employees/Projects/Sites have WPF CRUD editors, teams, encrypted entity attachments and employee photo preview; friendly relationship selectors and an in-app PDF viewer remain open. |
| Reminders | PARTIAL | Data model/service exist; native notification lifecycle remains unverified. |
| Installer/updates | PARTIAL/MISSING | WiX sources exist; MSI build/install, signing and complete updater are not verified. |

See [`AUDIT_REPORT.md`](AUDIT_REPORT.md) for findings and exact verification boundaries.

## Blockers before production

Windows 11 validation, MSI/SCM/ACL/DPAPI tests, full WPF modules, Android device validation, attachment synchronization, conflict UI, notification lifecycle, update signing and clean-machine installation are still required. No production-ready claim is made.


## 2026-12-05 — Lot sécurité BlobStore suivant

- Format de flux AES-GCM `IDL2` avec marque de fin explicite ; lecture `IDL1` conservée pour compatibilité.
- Troncature, corruption, migration plaintext, orphelins et écritures concurrentes couverts par les tests.
- Vérification actuelle : 57 tests réussis sous Linux/.NET 10.


## 2026-12-05 — Dashboard et documents WPF

Le desktop n’est plus limité à l’état du serveur : un dashboard français liste les documents et réalise la création/suppression via IPC sécurisé. Les endpoints serveur correspondants sont implémentés. Build et 58 tests passent sous Linux ; la validation visuelle/runtime reste Windows-only.


## 2026-12-05 — Clients et fournisseurs

Les services Clients/Fournisseurs couvrent désormais création, mise à jour, liste, validation du nom et suppression logique. Les endpoints IPC sécurisés `client.list/create/update/delete` et `supplier.list/create/update/delete` sont câblés au serveur. Le dashboard WPF français affiche les listes réelles et propose la création rapide via IPC. Validation : solution compilée sous Linux et 61/61 tests automatisés réussis, dont la persistance après réouverture SQLite. L’exécution WPF Windows, l’installation MSI, Android et les appareils physiques restent non vérifiés.


## 2026-12-05 — Employés, chantiers et projets

La migration v6 ajoute les profils employés (coordonnées, contact d’urgence, banque/CCP, assurance, photo/blob, statut et archivage), les chantiers, les projets et les équipes. Les services métier couvrent CRUD, recherche, filtres, tri, progression, budgets, relations client/responsable, archivage et affectation d’équipe avec chef d’équipe. Le serveur IPC expose les opérations correspondantes et le dashboard WPF français propose les onglets Employés et Projets/Chantiers avec listes et création réelle. Validation : build réussi et 64/64 tests réussis sous Linux, dont tests de persistance et de validation. Windows WPF réel, MSI et Android restent non vérifiés.


## 2026-12-06 — Hardening métier des équipes et référentiels

- Validation des e-mails et longueur des noms employés.
- Validation des coordonnées GPS (paire latitude/longitude et plages géographiques), des budgets finis/non négatifs, des codes devise, de la progression et de l'ordre des dates.
- Affectation d'équipe désormais atomique et protégée : projet actif, employés actifs, membres uniques et exactement un chef pour toute équipe non vide. Une validation échouée conserve l'équipe précédente.
- Audit explicite des limites restantes : les onglets WPF employés/projets sont encore des listes et créations rapides ; le CRUD visuel complet, l'éditeur de chantier, les pièces jointes liées aux entités et les tests IPC de bout en bout restent à réaliser. Ne pas annoncer le jalon complet avant ces travaux.

Validation automatisée ajoutée dans `EmployeeProjectHardeningTests.cs`; exécution réelle à confirmer par CI/Windows avant approbation du jalon.


## 2026-12-06 — Gestion WPF des employés, projets et chantiers

Une fenêtre WPF française dédiée est reliée au dashboard. Elle fournit des formulaires de création/modification/archivage pour les employés, chantiers et projets, avec recherche, filtres de statut là où ils existent, tri des colonnes, validation côté interface et rafraîchissement via IPC. L'éditeur d'équipe permet de choisir les membres, leur rôle et le chef ; le serveur applique les contrôles métier de façon transactionnelle. Les champs projet acceptent actuellement les identifiants client/chantier/responsable ; les sélecteurs recherchables restent à faire. Le champ photo accepte seulement un identifiant blob existant : import réel et pièces jointes liées aux entités restent non implémentés.

Build WPF compilé sous CI Linux ; la vérification runtime WPF réelle reste à faire sous Windows 11. Le dernier cycle CI avec le nouveau code UI est en cours.


## 2026-12-06 — Pièces jointes chiffrées par entité

La migration v7 ajoute `entity_attachment` pour les fiches employés, projets et chantiers. `EntityAttachmentService` utilise le BlobStore AES-GCM existant et vérifie le propriétaire, le type d'entité, la taille (5 Mo maximum), le hash et l'authenticité. IPC authentifié : `entity.attachment.list/add/download/delete`. Le ramasse-miettes BlobStore tient compte des références de pièces jointes d'entité afin de ne pas supprimer les blobs encore utilisés. WPF propose l'ajout, le téléchargement/enregistrement et la suppression des fichiers ; les images ajoutées à une fiche employé mettent à jour son champ photo. La prévisualisation et les tests IPC bout-en-bout restent à faire.


## Employees / Projects / Sites verification

Latest confirmed CI on `audit-and-foundation`: build passed, 71/71 tests passed, Phase 1 verification passed, and C# localization check passed. The branch remains separate from `main`; no merge was performed. Windows 11 WPF runtime validation and friendly client/site/manager selectors remain outstanding.


## Construction-site progress

Migration v9 adds construction-site status and progress fields. WPF, service validation, status filters and IPC are wired. CI passed on the current code: build successful, 71/71 tests, Phase 1 verification and localization check successful.


## 2026-12-06 — Contracts, Finance, Fleet and Calendar implementation

Implemented schema migrations v10–v13 on `audit-and-foundation`: contract numbering/relations; VAT-aware quotations/invoices with line and payment ledgers; vehicle/equipment assets and expenses; source-linked business reminders and persistent notifications. Added business services, authenticated IPC, French WPF workspaces, encrypted attachment support, and service/IPC tests. Detailed contracts and remaining release boundaries: `docs/CONTRACTS_FINANCE_FLEET_CALENDAR.md`. CI verification for the newest commit is tracked in GitHub Actions; do not infer Windows runtime or PDF printer verification from Linux CI.


## Contracts / Finance / Fleet / Calendar — CI confirmation

Latest confirmed workflow on `audit-and-foundation`, commit `1e4d4d0198d280b8d6f289150fa8156f9e915e81`: build passed, **83/83 tests passed**, Phase 1 verification passed, and the no-French-literals source check passed. This validates the Linux CI build/test path, not physical Windows 11 PDF printing or Android execution. No merge to `main`.


## Android / backup / update implementation

The Android companion now has an offline SQLCipher Room store, Android Keystore protected pairing credentials, fingerprint-pinned one-time pairing and mutual-TLS sync. WorkManager schedules sync every 15 minutes when connected. The Windows tray refreshes business deadlines hourly and surfaces unread persistent notifications. Encrypted backups are copied to connected removable USB drives and external copies are verified/retained. Offline restore CLI/script and an Ed25519 signed update manifest verifier/installer path are implemented. Release blockers and required physical checks: `docs/RELEASE_READINESS.md`.

Latest confirmed .NET CI: 85/85 tests passed, build, Phase 1 verification and source localization check passed on `084a4981c8d12473b9321cd37cc99f8c1dab2c39`. Android APK compilation runs in the separate Android CI job; see latest Actions run before distributing the artifact.


## Windows MSI and Android artifacts — CI success

GitHub Actions run `47586590042` on `audit-and-foundation` completed successfully. It built the self-contained WiX MSI and Android debug APK and passed the .NET build/test/Phase 1/localization job (**85/85 tests**). Artifacts: `ideal-windows-msi` (100,969,644 bytes) and `ideal-companion-debug-apk` (15,035,834 bytes). Download through the run's Artifacts section. This is a build validation, not a physical install/device test.


## Notification V1 branch CI status

Current branch: `notification-system-v1`, head `13548add08addb7c3ddb9e4865ff6e5d20b26bd5`. Successful Actions run [47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728): .NET build, 109/109 tests, Phase 1, localization, Android debug APK and self-contained Windows MSI build/upload. Artifacts: `ideal-windows-msi` (101,019,130 bytes), `ideal-companion-debug-apk` (15,036,981 bytes). Release readiness remains blocked on native notification delivery, Android reminder/task workflows, complete sync/calendar/document UI, device revocation, rollback and physical Windows/Android validation.
