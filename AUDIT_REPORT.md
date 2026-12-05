# IDEAL — Rapport d’audit initial

**Date :** 2026-12-05  
**Branche :** `audit-and-foundation`  
**Dépôt audité :** `lunderclub9-gif/ideall`, commit initial `1a04d44`

## Méthode et limites

Le dépôt complet a été cloné et inspecté : solution .NET, projets Windows/serveur, sécurité, données, synchronisation, sauvegardes, Android, tests, scripts CI et historique Git. Le SDK .NET 10 a été installé dans l’environnement de travail. Aucun runtime Windows, appareil Android ou installation MSI réelle n’est disponible ici ; ces points restent **UNVERIFIED**.

## Synthèse

| Domaine | Statut | Constat vérifié |
|---|---|---|
| Dépôt et historique | DONE | Branche de travail créée ; historique et état initial inspectés. |
| Build .NET/Linux | DONE | `dotnet build Ideal.slnx` réussi après correction. |
| Tests automatisés disponibles | DONE | 52/52 tests réussis sous Linux. |
| Chiffrement DB et backups | PARTIAL | Présents et testés, mais restauration Windows/DPAPI réelle non vérifiée. |
| Pièces jointes | BROKEN → corrigé dans cette branche | Le code initial écrivait les blobs en clair malgré `SECURITY.md`. AES-GCM en flux ajouté avec migration des anciens blobs. |
| IPC Windows ACL/SID | PARTIAL | Jeton et capture SID présents ; ACL et compte utilisateur standard non vérifiés sur Windows. |
| Synchronisation | PARTIAL | Push/pull, curseur, idempotence et conflits de base présents ; transfert de blobs et UI de conflit manquants. |
| Interface Windows | PARTIAL | Shell WPF fonctionnel pour état/sauvegarde, mais pas le produit documentaire complet. |
| Android | PARTIAL | Scaffold Compose/Room/SQLCipher/sync présent ; UI et validation sur appareil non vérifiées. |
| Modules métier | PARTIAL | Services et schémas présents ; workflows UI CRUD complets non démontrés. |
| Reminders/notifications | PARTIAL | Modèle et service présents ; notifications natives et reprise après redémarrage non vérifiées. |
| Packaging/mises à jour | MISSING/PARTIAL | Sources WiX présentes ; build MSI, signature et flux d’update non vérifiés ou incomplets. |

## Findings détaillés

### A-001 — Stockage de blobs en clair — CRITIQUE — corrigé

- **Fichier :** `src/Ideal.Data/BlobStore.cs`, `BlobStore.Store/Read`.
- **Avant :** `File.WriteAllBytes` et `File.ReadAllBytes` stockaient directement les pièces jointes.
- **Correction :** chiffrement AES-256-GCM chunké via `AesGcmStreamCipher`, nonce unique par fichier, écriture atomique, validation du hash SHA-256 plaintext après déchiffrement, rejet des chemins/hash invalides et migration paresseuse des anciens blobs plaintext.
- **Vérification :** test de round-trip, déduplication et assertion du magic `IDL1`; suite complète 52/52.

### A-002 — Attachement et référence blob non atomiques — ÉLEVÉ — partiellement corrigé

- **Fichier :** `src/Ideal.Data/BlobStore.cs`, `AttachmentService`.
- **Correction :** compensation du compteur si l’insertion de l’attachement échoue ; suppression du compteur dans une transaction SQL.
- **Reste :** un protocole de garbage collection et un test de crash/disk-full sont encore nécessaires.

### A-003 — Interface Windows incomplète — ÉLEVÉ — ouvert

- **Fichier :** `src/Ideal.Desktop/MainWindow.xaml`.
- **Constat :** l’écran expose surtout l’état du serveur et la sauvegarde ; il ne fournit pas encore les modules documents, dossiers, recherche, calendrier, appareils et dossiers métier exigés.
- **Correction requise :** brancher une navigation WPF française aux services IPC et implémenter les workflows de bout en bout.
- **Vérification :** tests WPF sur Windows 11 et scénarios UI réels.

### A-004 — Android non validé sur appareil — ÉLEVÉ — ouvert

- **Fichiers :** `android/`.
- **Constat :** architecture et dépendances présentes, mais pairing, Keystore, WorkManager, notifications, import de fichiers et reprise après reboot ne sont pas prouvés par un test instrumentation/device.
- **Vérification requise :** émulateur et appareil physique, réseau interrompu et redémarrages.

### A-005 — Windows/DPAPI/ACL/SCM — ÉLEVÉ — ouvert

- **Fichiers :** `src/Ideal.Server/IpcServer.cs`, `ServerPaths.cs`, `installer/`.
- **Constat :** la logique existe, mais Linux ne permet pas de confirmer ACL Named Pipe, SID propriétaire, DPAPI, service SCM, redémarrage et compte standard.
- **Vérification requise :** machine Windows 11 propre avec compte standard et installation MSI.

### A-006 — Synchronisation d’attachements et conflits — ÉLEVÉ — ouvert

- **Fichiers :** `src/Ideal.Sync/`, `android/`.
- **Constat :** le protocole de base est présent ; le transfert/récupération d’attachements et l’interface de résolution de conflit ne sont pas complets.
- **Vérification requise :** deux appareils hors ligne, édition simultanée, reprise upload et intégrité des blobs.

## Résultats réellement exécutés

```text
dotnet restore Ideal.slnx                 PASS
dotnet build Ideal.slnx --no-restore     PASS — 0 warning, 0 error
dotnet test ... --no-restore              PASS — 52 passed, 0 failed, 0 skipped
```

Ces résultats sont Linux/.NET uniquement. Ils ne valent pas preuve de fonctionnement Windows ou Android.

## Prochaines priorités

1. Ajouter les tests de migration plaintext→AES-GCM et de blob corrompu.
2. Remplacer le shell WPF par une navigation documentaire fonctionnelle via IPC.
3. Finaliser pairing/mTLS Android et transfert de blobs.
4. Tester MSI, SCM, ACL, DPAPI et notifications sur Windows 11.
5. Tester l’application Android sur appareil et compléter la reprise offline.
