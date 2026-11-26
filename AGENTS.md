# Star Seagulls Tools — consignes aux agents

Avant toute écriture, lire le préambule commun à jour : `W:\Codex_StarSeagulls_Web\docs\agent-preamble.md`, ou sa source https://github.com/Pecorus-Dev/star-seagulls-web/blob/main/docs/agent-preamble.md.

Le fichier `agent-preamble.md` présent ici est une copie historique de transmission. Ses anciens chemins ne remplacent pas la référence commune à jour et les indications suivantes.

## Dépôt et projets locaux

- Dépôt d'intégration : `W:\Codex_StarSeagulls_Tools\star-seagulls-tools`, remote `https://github.com/Pecorus-Dev/star-seagulls-tools.git`, branche `main`.
- `W:\Codex_StarSeagulls_Tools` est le dossier parent du projet, pas lui-même un dépôt Git. Les recherches locales et les worktrees qui s'y trouvent ne doivent pas être ajoutés en bloc au dépôt.
- Des worktrees existent déjà sous `W:\Codex_StarSeagulls_Tools\worktrees`. Toujours lire `git worktree list --porcelain` et vérifier leur propriétaire avant d'en créer un nouveau ou de toucher à leurs fichiers.
- Une tâche d'édition travaille sur une branche et un worktree dédiés. Un seul agent écrit dans un worktree ; la copie principale est réservée à l'intégration autorisée.
- Vérifier le remote, le commit de base, la branche et l'état local avant de commencer. Préserver les modifications existantes ; ne pas les stasher, les committer ou les rétablir à la place de leur auteur.
- Utiliser des ajouts Git explicites et relire le diff indexé. Pas de push forcé, de nettoyage destructif ni de changement de configuration partagée pour contourner un conflit.

## Lecture du jeu et préparation de fichiers

- L'original `W:\StarGameDev\ReadOnly_StarConflict` reste intact. Le dépôt d'intégration du jeu est `W:\Codex_StarSeagulls_Game_Writable`, ses tâches utilisent `W:\Codex_StarSeagulls_Game_Worktrees`.
- Les outils qui écrivent, patchent ou exécutent le jeu utilisent une copie ou un worktree de test explicitement attribué. Les outils d'analyse lisent les sources sans modifier leurs fichiers.
- Ne pas supposer que `client-review-existing` est libre : il porte des modifications antérieures à la mise en place des règles, à préserver pour revue.
- Le jeu complet et ses sauvegardes restent privés. Ne jamais ajouter au dépôt Tools des archives ou extraits de jeu dont la redistribution n'est pas autorisée ; séparer le code des outils, les métadonnées de recherche et les sorties de données.
- Publisher doit exclure des patchs les instructions d'agents, `.gitkeep`, README de gestion, fichiers `.publisher/` administratifs et sauvegardes locales. L'inventaire administratif n'est pas automatiquement le manifeste de distribution.
- Conserver les routes Web et les deux choix de canaux indépendants. L'authentification des métadonnées reste à approuver conjointement avant toute distribution ; aucun faux build sur le serveur public.

## Livraison

Exécuter les vérifications pertinentes de l'outil modifié. Pour des documents seuls, vérifier les liens et `git diff --check` sans extraire ou lancer inutilement le jeu. Fournir rôle, branche/worktree, SHA, fichiers modifiés, vérifications et décisions ouvertes. Distinguer un commit d'une publication ou d'un déploiement.

Les communications vers d'autres chats exigent l'autorisation utilisateur prévue par l'outil ; préparer une passation si elle n'est pas donnée. Ne modifier aucun autre dépôt au seul motif qu'il est accessible en lecture.
