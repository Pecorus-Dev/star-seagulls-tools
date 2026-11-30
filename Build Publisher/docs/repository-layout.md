# Rangement dans le dépôt Tools — 30 novembre 2026

À la demande du mainteneur, Build Publisher cohabite avec les autres outils dans son propre répertoire `Build Publisher` à la racine du dépôt `Pecorus-Dev/star-seagulls-tools`.

Ce dossier regroupe les trois projets .NET, les scripts de compilation/vérification, le choix de SDK `global.json`, les instructions et les documents de contrat/validation. Le SDK est limité à cet outil pour ne pas imposer sa version aux autres outils. Les comptes rendus précédents conservent leur contexte historique ; les chemins de compilation actuels sont dans le [README](../README.md).

Depuis la racine du dépôt :

```powershell
& './Build Publisher/verify.ps1'
& './Build Publisher/publish.ps1'
```

Les sorties compilées et les fixtures privées restent ignorées sous `Build Publisher/.publisher`, `bin` et `obj`. Le dépôt contient le code nécessaire à la reconstruction, sans contenu du jeu ni secrets. Les anciens dossiers locaux d'exécutables sont conservés.

Vérification après déplacement : compilation Release sans erreur ni avertissement, 106 contrôles moteur réussis, démarrage de l'interface et parcours synthétique avec sauvegarde/reprise réussis, préparation du dossier d'application réussie. Les tests Git/MSYS ont nécessité l'exécution hors sandbox Windows ; leurs dépôts et transferts sont des fixtures locales. Aucun jeu, serveur ou paquet réel n'a été publié.

Cette demande porte sur l'enregistrement de l'outil dans `main`, et n'ajoute pas d'écran de version/historique ni de connexion Forgejo. L'intégration Git n'atteste pas l'adoption Launcher/Web, la qualification Steam ou une publication du patch.