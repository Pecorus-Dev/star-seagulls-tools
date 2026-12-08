# Sources conservées pour Git Builder

Archive de l'implémentation Publisher avant séparation, conservée sans changement fonctionnel. Ces fichiers ne se trouvent dans aucun répertoire de projet .csproj actif : ils ne sont ni compilés ni distribués avec le Publisher recentré sur les paquets.

- Publisher.Core : SteamCmd, SteamMaintenance et MaintenanceGit.
- Publisher.Windows : assistant de maintenance Steam, intégration SteamCMD et réglages.
- Publisher.Tests : fixtures et contrôles correspondants, dont le faux processus SteamCMD.

Ils constituent une base de reprise pour le responsable Git Builder après son propre go. Ce dossier n'est pas encore une application Git Builder compilable : ses dépendances de lecture Git/LFS, inventaire et interface sont décrites dans la [passation](../docs/git-builder-handoff.md). Préparer les bibliothèques partagées et les projets avec attribution des fichiers avant extraction ; ne pas relancer ces tests archivés comme s'ils prouvaient l'application future.

Point de retour complet : tag Tools `publisher/pre-split-2026-12-01`, commit `562f9db2b06ef813b845c9661fa9fd539d8a7209`. Code fonctionnel de l'époque : `c9f06c8`. Les 224 contrôles et les six tailles d'interface de cette version ont été vérifiés avant refonte sur fixtures synthétiques. Le téléchargement réel Star Conflict, les imports réels et la recette du jeu n'ont pas été prouvés par ces tests.

Voir le [contrat d'entrée Publisher](../docs/publisher-input-contract.md), maintenant implémenté côté import ; son export par Git Builder reste à développer et tester par son responsable.
