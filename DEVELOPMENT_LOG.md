# IDEAL — Development Log

Newest entries first. One entry per session: what was done, files, tests, known bugs, next action.

---

## 2026-12-05 — Session 1: specification audit, then Phase 0 spike

**Owner instructions:** perform an audit of the master specification (no code); then, after explicit authorization, execute only the Phase 0 risk spike.

### Part A — Audit (no code)

Produced a full technical audit (feasibility per requirement, 10 internal contradictions, 18 critical problems C1–C18, stack comparison, threat model, backup/DR plan, update strategy, missing-feature classification, 8-phase roadmap, testing plan, 13 owner decisions, effort realism) and a complete rewritten specification `docs/IDEAL_Master_Project_Specification_v2_EN.md` (v2.0, 1,026 lines, Parts 0–19).

Key corrections delivered: single-writer desktop architecture; remote access as a capability matrix (no free commercial relay exists — verified); recoverable key hierarchy; incremental deduplicated backups with a storage model; two-stage Windows updater; normative sync protocol; performance budgets; effort estimate (≈31–39 developer-weeks).

External facts verified: .NET 8/9 EOL 2026-11-10, .NET 10 LTS to 2028-11-14; SQLCipher Community Edition free for commercial closed-source with attribution; Android 14 denies `SCHEDULE_EXACT_ALARM` by default; Android 15 caps `dataSync` FGS at 6 h/24 h; Tailscale/ZeroTier free tiers are non-commercial only; Cloudflare Tunnel requires a paid domain.

### Part B — Phase 0 spike (authorized)

**Created** (10 projects): `Ideal.Contracts`, `Ideal.Data`, `Ideal.Security`, `Ideal.Sync`, `Ideal.Backup`, `Ideal.Server`, `Ideal.IpcClient`, `Ideal.Client`, `Ideal.Desktop` (WPF), `Ideal.Tray` (WinForms), plus `tests/Ideal.Tests` and `scripts/phase0-verify.sh`.

**Implemented:** SQLCipher factory with hex-literal key and pragmas; migrations v1 (`document`, `change_log`, `applied_op`, `conflict`, `device`, `app_setting`); change-log `seq` + per-record `rev` with conflict insertion; Argon2id (m=64MiB, t=3, p=4) key wrapping with passphrase and recovery-code wraps; chunked AES-256-GCM (64 KB chunks, index-bound AAD); local PKI (P-384 CA, server cert, device certs, custom-root-trust validation, SHA-256 pinning); Ed25519 manifest/backup signing; pairing code with TTL, attempts and lockout; backup container (magic + manifest + signature + ciphertext) with streaming sign/verify; Kestrel mTLS host; named-pipe IPC with constant-time token check; daily backup scheduler with startup catch-up; `--migrate`/`--healthcheck`/`--provision` modes; Windows service hook (`UseWindowsService`, no-op off Windows); WPF status shell; tray supervisor; CLI harness with `sync-probe` and passphrase-only `restore`.

**Tests:** 28/28 pass (`dotnet test tests/Ideal.Tests`).

**End-to-end (`scripts/phase0-verify.sh`):** `SYNC_PROBE_PASS` (11/11), backup verified (3 documents, 69,967 bytes), restore into a separate data directory `ok:true` with 3 documents and a safety copy.

**Memory (Release, 4 GB Linux host):** workstation GC 168 MB idle / 189 MB after sync; server GC 174 / 198 MB.

**Bugs found and fixed this session:**

1. `Microsoft.Data.Sqlite` bundle silently replaced the SQLCipher provider — database was plain SQLite (fixed by `Microsoft.Data.Sqlite.Core` + `bundle_e_sqlcipher`).
2. AES-GCM header buffer 8 bytes for a 12-byte header — all encryption threw.
3. Recovery-code alphabet (30 symbols) with a 5-bit mask plus negative modulo — every code generation threw.
4. Provisioning wrapped a fresh random DEK instead of the server data key — backups unrestorable; only the end-to-end restore caught it.

**Known bugs / debt:** see `PROJECT_STATUS.md` (data key file without DPAPI wrap, probe certificate instead of pairing, no blob transfer, no `.resx`, no conflict UI, no field merge).

**Not verified:** everything Windows-specific, and the WPF/tray at runtime. Host is Linux.

**Next action:** owner answers D-01, D-02, D-04, D-10 → Phase 1 (MSI + service registration, first-run key setup with DPAPI wrap, pairing with SAS, `.resx`, CI with end-to-end restore).


## 2026-12-05 — Audit initial et chiffrement des pièces jointes

Le dépôt a été inspecté sur la branche `audit-and-foundation`. Une découverte critique a été confirmée : `BlobStore` écrivait les pièces jointes en clair, contrairement à `SECURITY.md`. La correction utilise désormais AES-256-GCM chunké via `AesGcmStreamCipher`, des écritures atomiques, la vérification du hash, une migration paresseuse des blobs legacy et une compensation des références si l’insertion SQL échoue. `Ideal.Data` référence explicitement `Ideal.Security`, et les tests fournissent la DEK et vérifient le conteneur `IDL1`.

Vérifications réellement exécutées : `dotnet restore Ideal.slnx` PASS ; `dotnet build Ideal.slnx --no-restore` PASS, 0 warning/0 erreur ; `dotnet test tests/Ideal.Tests/Ideal.Tests.csproj --no-restore` PASS, 52/52. Windows, MSI, DPAPI réel, Android sur appareil, notifications natives et synchronisation distante restent non vérifiés.


## 2026-12-05 — Durcissement BlobStore et flux IDL2

Le format de flux AES-GCM produit par les nouveaux blobs et backups est passé à `IDL2`, avec une marque de fin explicite qui permet de rejeter une troncature exactement à la frontière d’un bloc. La lecture des anciens flux `IDL1` reste compatible. `BlobStore` refuse désormais un fichier existant qui échoue à l’authentification ou à la vérification de hash, expose la détection/collecte des blobs orphelins, et les tests couvrent migration legacy, corruption, troncature, orphelins et écritures concurrentes.

Validation : build .NET PASS ; 57/57 tests PASS sous Linux.


## 2026-12-05 — Authentification de la fin de flux IDL2

La trame finale IDL2 est maintenant une vraie trame AES-GCM authentifiée : compteur dédié, nonce dérivé unique, AAD distinct, tag obligatoire et rejet des octets après la fin. Les contrôles de dépassement de compteur et de trames finales falsifiées sont couverts par les tests. La lecture IDL1 historique reste disponible.

Validation : build PASS, 58/58 tests PASS sous Linux/.NET 10.


## 2026-12-05 — Cycle blob/attachement sérialisé

La course identifiée dans `CollectOrphans()` a été corrigée au niveau du cycle complet. Un verrou partagé par toutes les instances de `BlobStore` protège la création, l’insertion d’attachement, la suppression, la découverte des orphelins et la suppression physique. Cette décision respecte l’architecture serveur single-writer ; la vérification SQL `NOT EXISTS` reste conservée comme défense supplémentaire.

Validation : build PASS, 58/58 tests PASS sous Linux/.NET 10.


## 2026-12-05 — Premier module WPF fonctionnel

Le shell desktop a été remplacé par un dashboard français branché à l’IPC réel. Il affiche les compteurs de documents/appareils, la synchronisation et la sauvegarde, liste les documents, permet de créer un document avec titre/dossier et de supprimer le document sélectionné avec confirmation. Le serveur expose désormais `document.create`, `document.update` et `document.delete` en plus de `document.list`, sans accès direct de l’UI à SQLite.

Validation : `dotnet build Ideal.slnx` PASS, `dotnet test tests/Ideal.Tests/Ideal.Tests.csproj` PASS avec 58/58 tests. Le runtime WPF, l’accessibilité et l’impression restent à valider sur Windows 11 réel.


## 2026-12-05 — Clients/Fournisseurs : premier flux fonctionnel

Les services `ClientService` et `SupplierService` ont été finalisés pour le CRUD courant avec validation des noms, horodatage et suppression logique. Le serveur IPC expose les listes, créations, mises à jour et suppressions des deux référentiels. Le dashboard WPF français affiche les listes issues du serveur et permet la création rapide sans accès direct à SQLite.

Validation : `dotnet build Ideal.slnx --no-restore` réussi ; `dotnet test tests/Ideal.Tests/Ideal.Tests.csproj --no-restore` réussi avec 61/61 tests. Les nouveaux tests couvrent validation, CRUD, suppression logique et persistance après réouverture de la base. Le runtime WPF/Windows, MSI, Android et appareils physiques restent non vérifiés sur l’hôte Linux.


## 2026-12-05 — Employés, chantiers et projets

Une migration v6 versionnée a été ajoutée. Elle crée les tables `employee`, `construction_site`, `project` et `project_team`, avec index de recherche, liens client/responsable et suppression logique. Les nouveaux services implémentent les profils employés, contacts d’urgence, informations banque/assurance, statut, photo/blob, archivage, sites géographiques, projets avec budget/dates/statut/progression, relations client et responsable, ainsi que les équipes et chefs d’équipe. Les endpoints IPC et les onglets WPF français listent et créent les employés et projets via le serveur sécurisé.

Validation : `dotnet build Ideal.slnx --no-restore` réussi et `dotnet test tests/Ideal.Tests/Ideal.Tests.csproj --no-restore` réussi avec 64/64 tests. Les tests couvrent validation, CRUD, recherche, archivage, équipes et persistance après réouverture SQLite. Aucun runtime Windows ou appareil Android n’a été prétendu validé.


## 2026-12-06 — Durcissement Employees / Projects / Sites

Le premier audit du code a confirmé que les services et IPC existaient déjà, mais que les interfaces WPF étaient encore limitées à des listes et formulaires de création rapide. Durcissement métier : validation e-mail/employé, coordonnées géographiques, budget/devise/progression/dates, et affectation d'équipe transactionnelle avec un chef unique et uniquement des employés actifs. Ajout de tests ciblés pour les règles et la persistance. Les écrans de profil complets, les opérations documentaires/attachments attachées aux entités, la gestion dédiée des chantiers et la validation runtime Windows demeurent explicitement ouverts.


## 2026-12-06 — IPC équipe projet et réparation CI

Ajout de l'endpoint authentifié `project.team.set`, qui passe par les règles métier de validation et conserve l'affectation existante si la nouvelle équipe est invalide. Le premier cycle CI sur les changements a compilé la solution sans avertissement et exécuté 68/68 tests avec succès. Le job de vérification Phase 1 échouait ensuite car son script cherchait les DLL dans `bin/Debug` alors que le pipeline ne construit que `Release`; les chemins du script ont été alignés sur `Release`. Le dernier endpoint IPC doit encore être inclus dans le prochain cycle CI.


## 2026-12-06 — Pièces jointes chiffrées Employees / Projects / Sites

Migration v7 et service `EntityAttachmentService` ajoutés : pièces jointes génériques liées aux employés, projets et chantiers, stockées via BlobStore chiffré AES-GCM, avec limites de taille, validation du propriétaire et opérations add/list/download/delete. Les endpoints sont exposés via IPC local authentifié. Le nettoyage des blobs orphelins prend désormais en compte les références `entity_attachment`. WPF permet de sélectionner, télécharger et supprimer les fichiers ; les images JPEG/PNG d'un employé sont également enregistrées comme référence de photo. Tests de cycle de vie chiffré ajoutés. Build/test/Phase 1 doivent être confirmés par le cycle CI courant ; aperçu photo et vérification runtime Windows restent ouverts.


## 2026-12-06 — Aperçu photo et ouverture des documents

L'interface WPF affiche maintenant l'aperçu de la photo employé à partir de sa pièce jointe chiffrée. Les pièces jointes peuvent être ouvertes dans l'application par défaut de Windows, téléchargées vers un emplacement choisi et supprimées ; l'impression s'effectue depuis l'application associée. Le lecteur PDF intégré et l'impression directe depuis IDEAL restent hors périmètre de cette livraison.


## 2026-12-06 — Vérification bout-en-bout des modules

Ajout d'un test IPC intégré couvrant création d'employés, création de projet, affectation d'équipe avec chef unique et cycle add/list/download/delete des pièces jointes. Le dernier CI confirmé sur `audit-and-foundation` est entièrement vert : build réussi, 71 tests réussis (0 échec), vérification Phase 1 réussie et contrôle des chaînes C# localisées réussi. Aucun merge vers `main`.


## 2026-12-06 — Statut et avancement des chantiers

Migration v8/v9 ajoute le statut (`planned/active/paused/completed`) et l'avancement (0–100) aux chantiers. Le service, les filtres, l'interface WPF et les endpoints IPC sont reliés. Les tests vérifient validation, mise à jour, filtrage et persistance. CI confirmé : build réussi, 71 tests réussis, Phase 1 réussie, contrôle de localisation réussi.


## 2026-12-06 — Contrats, facturation, parc et agenda

- Migration v10: contrats numérotés automatiquement, relations client/projet/chantier, archivage et pièces jointes BlobStore chiffrées.
- Migration v11: devis/factures, numérotation unique, calcul HT/TVA/TTC en decimal, lignes, paiements partiels et solde restant.
- Migration v12: véhicules/équipements, affectations, échéances assurance/contrôle/maintenance, dépenses et documents chiffrés.
- Migration v13: agenda, notifications persistantes et génération idempotente des échéances contrats/factures/parc.
- Interfaces WPF françaises et IPC authentifié ajoutés pour chaque module. Les aperçus contractuels/financiers s'impriment via Windows PrintDialog; l'export PDF passe par Microsoft Print to PDF.
- Limites : pas encore de toast Windows natif ni de scheduler de fond; agenda date-range (pas grille mensuelle); validation physique Windows/Android requise; documents imprimés à faire vérifier pour conformité juridique/fiscale.


## 2026-12-06 — CI confirmation des quatre modules métier

Le workflow GitHub Actions sur `1e4d4d0198d280b8d6f289150fa8156f9e915e81` est entièrement vert : build réussi, **83/83 tests**, Phase 1 verification réussie et contrôle des littéraux français dans les sources réussi. La validation runtime WPF/Windows et Android reste distincte.


## 2026-12-06 — Android, backup, notifications and updates

- Android companion: encrypted SQLCipher Room database, Android Keystore secret protection, fingerprint-pinned pairing claim, mTLS client certificate storage, paginated sync, local outbox and 15-minute WorkManager scheduling.
- Desktop pairing: one-time session ID/code/SAS and TLS fingerprint are displayed in French WPF; HTTPS pairing claim returns the client PFX and local CA.
- Backup: every completed encrypted backup is copied to detected removable USB drives; copy SHA-256 is checked and external retention is applied. Added offline verification/restore CLI and PowerShell stop/verify/confirm/restore/restart workflow.
- Notifications: Windows tray checks unread persistent notifications, refreshes business deadlines hourly and displays balloon alerts.
- Updates: Ed25519 manifest verifier, key generation/signing CLI, background tray checker and verified MSI install via UAC; signed release workflow added. Automatic updates remain intentionally disabled until the repository owner provisions the private signing seed secret and public key variable.
- Installer: win-x64 publishing changed to self-contained. MSI must still be built and physically tested on Windows 11.


## 2026-12-06 — CI MSI et Android réussis

Le workflow GitHub Actions `47586590042` a terminé avec succès : compilation MSI WiX autonome win-x64, compilation APK Android debug, build .NET, **85/85 tests**, Phase 1 et contrôle de localisation. Artefacts publiés : `ideal-windows-msi` (100 969 644 octets) et `ideal-companion-debug-apk` (15 035 834 octets). Le test d'installation Windows et les tests sur appareil Android restent physiques.


## 2026-12-06 — Notification V1 full CI package build

On `notification-system-v1`, GitHub Actions run [47587376728](https://github.com/lunderclub9-gif/ideall/actions/runs/47587376728) completed successfully: .NET build, 109/109 tests, Phase 1 verification, source localization check, Android debug APK build/upload and self-contained Windows x64 MSI build/upload. Artifacts: `ideal-windows-msi` (101,019,130 bytes) and `ideal-companion-debug-apk` (15,036,981 bytes). These are build artifacts only; physical install, device pairing, native notifications, restore and update tests remain open.
