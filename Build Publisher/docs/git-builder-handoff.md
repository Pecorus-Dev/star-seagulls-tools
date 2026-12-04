# Passation Git Builder — séparation approuvée le 1 décembre 2026

## Décision du mainteneur et limite de cette livraison

Le mainteneur approuve la séparation entre un outil visuel de maintenance du jeu privé, nommé **Git Builder**, et **Build Publisher**, centré sur les paquets distribuables au launcher. Il demande au Coordinateur Neo de créer le chat de l'agent Git Builder avec cette passation. Sa mission initiale est de prendre connaissance du contexte puis d'attendre les échanges du mainteneur. **Le go ultérieur reçu dans le chat Publisher lance seulement sa refonte, documentée ci-dessous ; il ne lance pas le développement Git Builder.**

Le code Publisher avant séparation est conservé dans le dépôt Tools, sous `Build Publisher/`, branche `agent/publisher/build-publisher`, code fonctionnel au commit `c9f06c8ce55ae150d44b92bde725c412c6668e38`. Les commits précédents apportent la maintenance Steam (`58953e4`) et SteamCMD (`8d582b9`). Cette note est ajoutée dans un commit documentaire ultérieur. Ne pas confondre sauvegarde sur une branche distante, intégration dans main et publication d'un paquet.

## Mise à jour après le go de refonte Publisher

Publisher importe désormais le [contrat versionné](publisher-input-contract.md) et son [schéma machine](publisher-input.schema.json), sélectionne la baseline depuis la référence importée et vérifie les contenus sans dossier Steam local. Les composants de maintenance ci-dessous ont été déplacés à l’identique dans legacy-git-builder, hors compilation Publisher. Les liens ont été ajustés. Leur reprise/export côté Git Builder reste à attribuer par son responsable ; le go Publisher ne déclenche pas son développement. Le contrat proposé dans cette note possède donc maintenant une implémentation d’import concrète à examiner.

## Rôles futurs

**Git Builder** : acquérir les originaux Steam via SteamCMD ; inventorier et qualifier les baselines ; maintenir la lignée privée `upstream/steam` avec tags de baseline immuables ; préparer les adaptations dans des worktrees isolés ; présenter les conflits et suivre les essais ; proposer une interface visuelle pour examiner les changements locaux, sélectionner explicitement les fichiers, créer les commits, envoyer les contenus Git/LFS et préparer les tags/publications avec notes. Les étapes locales, envoi distant et intégration doivent rester compréhensibles et distinctes. Les nouveaux écrans généraux de commit, de tag et de création de publication ne sont pas encore implémentés dans Publisher.

**Build Publisher** : sélectionner une publication Forgejo figée, sa baseline compatible qualifiée et, si disponible, le paquet précédent ; comparer les contenus effectifs ; classer les changements multijoueur/Solo ; préparer le patch complet nécessaire à une installation ou un saut de versions ; produire manifeste, empreintes, provenance, notes et signatures ; organiser la validation précise, l'envoi beta, la vérification HTTPS puis l'annonce du canal en dernier ; suivre la recette via launcher et promouvoir exactement les contenus beta en stable après accord. Le choix du clone devient une configuration/cache technique et l'original manuel une option avancée contrôlée.

**Launcher** : contrôler le build et les fichiers réels du joueur, refuser une base non supportée, appliquer les téléchargements utiles et gérer conflits, interruptions, retraits/restaurations. **Web** : héberger les fichiers immuables et les index HTTPS. SFTP/SSH est un moyen de transport à qualifier ; un dépôt de fichiers seul ne constitue pas une publication vérifiée.

## Composants existants à reprendre ou partager

Les chemins ci-dessous sont relatifs à `Build Publisher/`. Préparer une extraction concertée plutôt qu'une duplication durable de deux moteurs divergents.

| Composants | Capacités disponibles | Destination envisagée |
| --- | --- | --- |
| [SteamCmd.cs](../legacy-git-builder/Publisher.Core/SteamCmd.cs) | Réglages sans mot de passe, connexion interactive, recherche du build public, acquisition Windows dans un dossier neuf, contrôle de fin/build/empreintes, interruption, verrou par exécutable | Git Builder |
| [SteamOriginal.cs](../Publisher.Core/SteamOriginal.cs), [SteamDetection.cs](../Publisher.Core/SteamDetection.cs) | Détection Steam, inventaires, exclusions, rejet des liens et séparation des dossiers | Git Builder ; lecture des preuves partagée avec Publisher |
| [SteamMaintenance.cs](../legacy-git-builder/Publisher.Core/SteamMaintenance.cs), [MaintenanceGit.cs](../legacy-git-builder/Publisher.Core/MaintenanceGit.cs) | Comparaison officielle, import sparse via filtres LFS, qualification externe liée au commit, journal et verrou, publication atomique baseline/tag après approbation, adaptation isolée, conflits et recette attestée, branche d'intégration distincte de main | Git Builder |
| [SteamMaintenanceForm.cs](../legacy-git-builder/Publisher.Windows/SteamMaintenanceForm.cs), [SteamMaintenanceForm.SteamCmd.cs](../legacy-git-builder/Publisher.Windows/SteamMaintenanceForm.SteamCmd.cs), [SteamCmdSettingsForm.cs](../legacy-git-builder/Publisher.Windows/SteamCmdSettingsForm.cs) | Assistant Windows existant en quatre étapes et réglages SteamCMD | Réutilisation/adaptation Git Builder après go |
| [GitSource.cs](../Publisher.Core/GitSource.cs), [GitRefresh.cs](../Publisher.Core/GitRefresh.cs), [GitEnvironment.cs](../Publisher.Core/GitEnvironment.cs), [ExternalTools.cs](../Publisher.Core/ExternalTools.cs), [SafePaths.cs](../Publisher.Core/SafePaths.cs) | Lecture des commits et vérification des vrais contenus LFS, rafraîchissement, exécution structurée et chemins contrôlés | Bibliothèque commune à étudier |
| [Forgejo.cs](../Publisher.Core/Forgejo.cs), [ForgejoSettingsForm.cs](../Publisher.Windows/ForgejoSettingsForm.cs), [WindowsCredentials.cs](../Publisher.Windows/WindowsCredentials.cs) | Consultation/sélection des publications et notes ; connexion API et conservation Windows des autorisations | Partage possible ; création de publication à concevoir |
| [InterfaceScale.cs](../Publisher.Windows/InterfaceScale.cs) | Lisibilité de 100 à 250 %, mémorisée, fenêtres redimensionnables/défilantes | Réutilisation possible pour les deux applications |
| [Builder.cs](../Publisher.Core/Builder.cs), [Publishing.cs](../Publisher.Core/Publishing.cs), [Signing.cs](../Publisher.Core/Signing.cs), [SshHttpsTransport.cs](../Publisher.Core/SshHttpsTransport.cs) | Paquet joueur, vérification, signatures et protocole d'envoi/annonce | Reste dans Publisher |

Tests récupérables : [SteamMaintenanceChecks.cs](../legacy-git-builder/Publisher.Tests/SteamMaintenanceChecks.cs), [SteamCmdChecks.cs](../legacy-git-builder/Publisher.Tests/SteamCmdChecks.cs), [InterfaceScaleChecks.cs](../Publisher.Windows/InterfaceScaleChecks.cs), ainsi que les fixtures Git/LFS et les contrôles Forgejo existants. Voir aussi le [guide Steam](publisher-steam-maintenance.md) et le [README](../README.md).

## Contrat de passage à définir avant extraction

Git Builder doit pouvoir fournir à Publisher une référence de publication et un commit candidat figés, une baseline figée, sa preuve de qualification liée à l'inventaire effectif, le build Steam et les manifestes, la provenance, les notes et les résultats de compatibilité/recette pertinents. Publisher devra contrôler ces éléments et relire les contenus Git/LFS ; il ne devra pas exporter silencieusement le dossier de travail modifié.

Le fichier actuel `SteamQualification` et les journaux sont des bases concrètes, pas encore un contrat complet de transfert entre deux applications. Éviter les ressaisies manuelles et distinguer un original qualifié de la compatibilité attestée du mod. Les schémas, responsabilités de bibliothèque commune et emplacement définitif `Git Builder/` dans Tools restent à préciser avec le mainteneur. Aucun déplacement de fichiers n'est fait maintenant.

## Sécurité des données et limites prouvées

- Le jeu complet reste dans Forgejo privé et dans les dossiers privés attribués. GitHub Tools ne reçoit que code, tests synthétiques et documentation. Seuls les contenus modifiés autorisés sont destinés aux joueurs ; Git Builder n'est pas un distributeur du jeu complet.
- Ne jamais effectuer de reset/clean/stash du travail d'autrui, staging global, push forcé, déplacement de tags existants ou modification implicite de main. Une interface visuelle ne dispense pas de la revue ni de la résolution humaine des conflits binaires.
- Les worktrees et caches existants sont à préserver. L'import Steam sparse évite une copie complète supplémentaire ; l'adaptation matérialise un dossier complet de test et LFS conserve les nouvelles versions binaires. Les acquisitions neuves/partielles ne sont pas supprimées automatiquement.
- Les mots de passe Steam/Steam Guard sont saisis dans SteamCMD ; Publisher ne les stocke pas. Sa session est gérée par SteamCMD. L'accès Git SSH et l'accès API Forgejo sont distincts. Aucune clé privée ne doit être placée dans Git, les paquets ou le Web.
- Validation existante : 224 contrôles moteur sur fixtures synthétiques et parcours Windows aux six tailles proposées. Vrais processus Git/LFS locaux ; faux SteamCMD exécuté comme processus Windows ; aucun exécutable de jeu lancé.
- Le téléchargement réel Star Conflict via SteamCMD, l'accès anonyme ou les droits de compte et sa session restent à vérifier. Le build exact de l'ancienne référence ReadOnly n'est pas certifié par sa seule détection. Aucun import réel Steam, recette client/MP/Solo réelle, transfert Web ou paquet beta/stable n'a été réalisé par ces développements.
- Les migrations de baseline et l'extension des builds acceptés par le launcher requièrent un contrat cohérent testé. La proposition Web seule ne vaut pas raccordement Launcher réalisé ni accès/signature opérationnels.

## Consignes de prise en charge pour le Coordinateur

Créer le chat **Git Builder**, lui fournir cette note et les consignes communes, lui demander une lecture et une synthèse des questions à traiter plus tard. Attendre le mainteneur avant de développer ou manipuler le jeu. Au démarrage effectif, vérifier racines, origin, branche, SHA, status et liste des worktrees ; utiliser sa propre branche et son propre worktree Tools. Le dossier parent Tools n'est pas un dépôt.

Les emplacements du dépôt privé, de l'original et les consignes d'isolation sont documentés dans les AGENTS.md et le préambule commun. Lire `W:\Codex_StarSeagulls_Web\docs\agent-preamble.md` avant écriture. L'ancien import du jeu sous Web `.imports/Star-Seagulls-Game` a été supprimé ; ne pas le supposer disponible. Aucun changement dans Launcher/Web ne relève de cet agent sans attribution distincte.

La refonte Publisher est traitée dans son chat après le go reçu. L'extraction suivante vers un Git Builder actif nécessite une attribution des fichiers pour éviter deux écrivains. Le Coordinateur doit vérifier l'état distant et l'intégration des commits Publisher avant toute intégration Tools ; ne pas remplacer main en bloc ni toucher aux autres répertoires d'outils.
