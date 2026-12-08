> Historique du parcours à quatre étapes. Le parcours courant à cinq étapes et ses sources locales/mixtes sont décrits dans [Choisir les sources](source-modes.md).

# Publisher — livraison du parcours guidé

Plan [Publisher — préparation guidée du build](https://chatgpt.com/space/page_57f27fb60ffc8191bf79715695fdf760), accepté dans son ensemble puis développement explicitement demandé par le mainteneur le 29 novembre 2026. Cette évolution conserve le moteur et le contrat de distribution de la première livraison ; elle change la préparation dans l'application Windows et les contrôles de sources.

Base de l'évolution : `78a949efd4dfa484bfe36da5458b66cb3d88973a`. Branche dédiée conservée : `agent/publisher/build-publisher`. Worktree : `W:\Codex_StarSeagulls_Tools\worktrees\build-publisher`, un seul écrivain. Aucun autre dépôt/worktree modifié, aucune intégration, aucun push ni publication réelle. Le contrat précédemment validé a déjà été transmis au Coordinateur Neo sur instruction du mainteneur ; cette évolution ne prétend pas que ses consommateurs sont raccordés.

## Parcours livré

**1. Sources → 2. Version et contenu → 3. Vérifications → 4. Paquet prêt**

| Étape | Parcours normal |
| --- | --- |
| Sources | Clone et original préremplis, actualisation Forgejo, détection Steam, choix puis gel du candidat et récupération LFS des deux commits |
| Version et contenu | Version et notes saisies dans l'application, sélection de la publication précédente si elle existe, classement des différences dans un tableau avec usages en français et motifs |
| Vérifications | Rapport complet, exclusions, taille et blocages ; préparation inaccessible tant que le rapport n'est pas valide |
| Paquet prêt | Résumé, dossier et empreinte du paquet immuable ; publication beta et promotion stable toujours explicites et soumises à leurs preuves/approbations |

Le fil et Précédent permettent le retour aux étapes validées. Une simple consultation, y compris un retour avec Suivant, conserve les résultats. Modifier les sources ou le contenu invalide les résultats dépendants. Un ancien paquet reste sur disque mais est désélectionné des actions de publication. « Paquets conservés… » ouvre un paquet vérifié dans une vue séparée, indépendante du brouillon.

Les paramètres techniques restent accessibles dans des zones repliées. Le build du patch est proposé à partir du manifeste précédent s'il est sélectionné. Les exclusions administratives sont préclassées ; les autres fichiers demandent un usage et un motif. Un fichier « À examiner » n'est pas exporté silencieusement : le moteur le signale comme non classé et bloque le paquet. Les fichiers personnels au nom inhabituel restent à exclure/préserver pendant la revue humaine. Les notes et règles sont matérialisées automatiquement dans le dossier privé du brouillon pour le moteur existant.

## Sources et propreté de la référence

L'actualisation vérifie l'origin Forgejo attendu, puis récupère les branches sous `refs/remotes/origin/` et les tags sous `refs/publisher/tags/`. Elle ne fait ni checkout, pull, nettoyage, prune, changement de branche active ou réécriture d'une branche locale. Elle compare les références effectivement récupérées avec l'annonce distante ; une évolution pendant cette opération demande un nouvel essai. Le candidat doit être un commit accessible depuis les branches/tags récupérés ; un commit uniquement local est rejeté. Une actualisation ne déplace pas un candidat déjà figé. À la reprise après fermeture, une actualisation est de nouveau exigée.

L'application utilise Git/OpenSSH sans interaction de mot de passe ni acceptation automatique de clé hôte (`BatchMode=yes`, `StrictHostKeyChecking=yes`). Les accès doivent déjà être configurés sur le poste. Après sélection, `git lfs fetch origin <baseline> <candidat>` récupère les contenus des deux commits dans le cache, sans matérialiser ou modifier l'installation active. Le moteur relit les contenus LFS et vérifie tailles/SHA-256. Un cache LFS absent/altéré bloque ; aucun pointeur n'est déclaré équivalent au contenu effectif.

La détection Steam lit uniquement `steamapps/appmanifest_212070.acf` dans l'original choisi. Le parseur contrôle structure, AppID, build, dépôts et doublons, et lie la détection au hash du fichier. Ce fichier est relu avant analyse/préparation pour refuser une identité changée. L'AppID réel observé est `212070`, build déclaré `26399053`, dépôts/manifeste `212071 → 4671880549512631840`, `212072 → 2395171073235023620`.

La détection et la qualification restent distinctes : l'attestation doit correspondre à cette identité et, dans le moteur, au commit/inventaire exacts. Aucun identifiant n'est inventé et aucune copie propre n'est certifiée par simple lecture de l'appmanifest. La méthode de [qualification Steam](publisher-steam-qualification.md) reste nécessaire. Les fichiers `steamapps` sont exclus des contenus distribués.

## Sauvegarde et reprise

Le brouillon conserve les champs incomplets, notes, règles, commits figés et étape atteinte. Il est sauvegardé après 500 ms sans nouvelle édition, après les actions/navigation et à la fermeture, sous `%LOCALAPPDATA%\StarSeagullsPublisher\preparation`. `--data-directory <dossier privé>` permet un profil distinct. Aucune clé, approbation de publication ou signature privée n'entre dans le brouillon.

L'écriture utilise un temporaire unique, vidage disque puis renommage ; le précédent snapshot est conservé. Une nouvelle préparation archive le brouillon précédent dans un fichier unique avant remplacement. Une seule instance possède un profil grâce à un verrou exclusif. Les erreurs de sauvegarde sont affichées ; un échec ne doit pas être pris pour une sauvegarde réussie.

À la réouverture, l'accueil propose « Reprendre ma préparation » et « Nouvelle préparation ». La reprise réaffiche l'étape atteinte et le commit exact, mais ne rétablit aucun état « rapport vérifié » ni sélection de publication. Il faut revérifier les sources puis le rapport avant de préparer. Le dernier paquet est conservé distinctement et peut être ouvert explicitement. Aucun transfert ne démarre à la reprise. Les anciennes sessions `BuildRequest` peuvent être importées.

## Vérifications exécutées

- Compilation Release : **0 erreur, 0 avertissement**.
- `publisher/verify.ps1` : **95 contrôles moteur réussis**, puis deux smoke tests Windows réussis : création/fermeture du formulaire et parcours complet de préparation.
- Le test du formulaire couvre sources figées injectées, progression, retour par le fil et avec Suivant, rapport lié à la grille, sauvegarde d'une cellule dont l'édition est encore active, sauvegarde/reprise avec invalidation des contrôles, nouvelle analyse/préparation puis désactivation de la publication après modification des notes, et nouvelle préparation avec archivage du dernier brouillon et conservation du paquet précédent. Il n'émet aucune requête réseau et injecte la détection Steam ; les implémentations correspondantes sont testées séparément.
- Les tests Git exécutent réellement fetch/ls-remote contre un dépôt bare synthétique local : conservation de HEAD et des fichiers sales, candidat non poussé rejeté, actualisation après évolution du dépôt, commit figé conservé, mauvais origin, annulation et accès indisponible.
- Les tests Steam couvrent une ACF synthétique valide, AppID erroné, build non numérique, clé dupliquée, document tronqué, fichier absent et exclusion du patch.
- Les tests du brouillon couvrent accès futur bloqué, retour sans invalidation, dépendances invalidées, conservation d'ancien paquet, reprise exacte sans état de confiance réutilisé, écriture atomique/backup, temporaire interrompu, archivage avant nouvelle préparation, propriétaire unique, schéma/étape invalides.
- Contrôle Windows réel : écran Sources et états verrouillés observés, bouton de détection exécuté sur les seules métadonnées ReadOnly avec le build réel déclaré `26399053`, fermeture puis accueil de reprise et bouton « Reprendre ma préparation » exécutés. Aucun jeu ou serveur lancé ; aucune action d'actualisation Forgejo réelle ou de publication déclenchée.
- `git diff --check` : vérifié à la livraison. Le dossier `.publisher/app` est régénéré et son lancement vérifié séparément.

La suite Git locale a nécessité une exécution hors sandbox après une erreur Windows/MSYS `NtCreateDirectoryObject ... 0xC0000022` sur un clone synthétique. L'exécution autorisée est restée limitée aux fixtures locales et à leur dépôt bare ; aucun serveur Forgejo/Web n'a été contacté. Les dossiers `.publisher/tests-*` conservent les fixtures et résultats de chaque exécution pour la revue locale.

## Limites et passation

L'actualisation a été vérifiée sur un dépôt local simulé, pas sur le Forgejo réel. La récupération LFS distante est implémentée et compilée ; aucun téléchargement depuis Forgejo n'a été effectué pendant la recette de cette évolution. Le contrôle LFS effectif reste couvert par les fixtures du moteur. Les listes de fichiers sont des métadonnées en mémoire ; l'inventaire des gros blobs est en streaming. L'annulation ne coupe pas un inventaire au milieu d'un blob ; fermer pendant une action demande d'attendre sa fin avant de fermer à nouveau.

La sauvegarde est un profil courant avec archives locales, pas un gestionnaire de plusieurs projets. Les archives et le dossier privé doivent être sauvegardés selon l'organisation du mainteneur. Les dialogues natifs de fichiers restent ceux de Windows ; le contrôle visuel précédent avait rencontré une limite du pilote d'automatisation pour leur saisie. Le chargement des données et la progression sont testés par le formulaire lui-même.

Les prérequis externes demeurent : qualification réelle de Steam, raccordement/tests croisés Launcher/Web, preuve de confiance et compatibilité serveur, accès de publication opérationnel, approbation du paquet beta précis, recette Launcher multijoueur/Solo/installation/saut/restauration puis accord stable. Aucun de ces résultats n'est déduit de la validation du plan ou du succès des tests locaux.
