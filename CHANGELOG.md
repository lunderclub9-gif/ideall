

## Non publié — branche audit-and-foundation

### Sécurité

- Chiffrement AES-256-GCM authentifié des blobs de pièces jointes.
- Écritures atomiques et validation de l’identité SHA-256 du contenu.
- Migration paresseuse des anciens blobs plaintext avec conservation de la compatibilité.
- Tests de stockage mis à jour ; 52 tests passent sous Linux.


### Sécurité — lot suivant

- Flux AES-GCM IDL2 avec marque de fin et compatibilité de lecture IDL1.
- Rejet des blobs corrompus ou incomplets lors de la déduplication.
- Détection et collecte des blobs orphelins.
- Tests de concurrence et de migration legacy ajoutés.


### Sécurité — framing IDL2

La marque de fin des nouveaux flux est désormais authentifiée par AES-GCM, avec rejet des trames finales falsifiées et des octets supplémentaires.


### Intégrité des données — concurrence

Le cycle de vie des blobs et des attachements est sérialisé afin d’empêcher une collecte concurrente de supprimer un fichier qui vient d’être référencé.


### Desktop et IPC

- Dashboard WPF français relié aux données réelles du serveur.
- Liste, création et suppression confirmée des documents via IPC.
- Endpoints `document.create`, `document.update` et `document.delete` ajoutés au serveur.


### Référentiels Clients/Fournisseurs

- CRUD métier avec validation, horodatage et suppression logique.
- Endpoints IPC sécurisés pour les listes, créations, mises à jour et suppressions.
- Panneau WPF français connecté aux données réelles et création rapide.
- 61 tests automatisés réussis sous Linux, avec test de persistance après réouverture SQLite.


### Employés, chantiers et projets

- Migration v6 avec profils employés, contacts d’urgence, banque/CCP, assurance, photo/blob, statuts et archivage.
- CRUD des chantiers et projets avec client, responsable, dates, budget, statut et progression.
- Gestion des équipes de projet et chefs d’équipe.
- Endpoints IPC et onglets WPF français connectés aux données réelles.
- 64 tests automatisés réussis sous Linux.
