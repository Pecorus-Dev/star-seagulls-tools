> Copie historique de transmission. Pour les consignes actives, lire [AGENTS.md](AGENTS.md) et le [préambule commun versionné](https://github.com/Pecorus-Dev/star-seagulls-web/blob/main/docs/agent-preamble.md). Les chemins et liens relatifs de la copie ci-dessous peuvent être anciens ; son contenu est conservé pour préserver les travaux existants.

# Préambule commun des agents Star Seagulls

Accord de travail préparé le 26 novembre 2026 à la demande du mainteneur. Objectif : permettre plusieurs travaux sans écraser les modifications d'autres agents, confondre les dépôts ou publier des contenus non autorisés.

## Prompt à fournir à chaque nouvel agent

Copier le bloc suivant en précisant le rôle, la mission et le périmètre autorisé. Un worktree n'est pas encore « attribué » tant que son existence et sa branche n'ont pas été vérifiées.

```text
Tu travailles sur Star Seagulls.
Rôle : <nom du rôle>.
Mission : <résultat concret attendu>.
Dépôt/périmètre autorisé : <chemin et remote, ou constat à vérifier>.
Worktree attribué : <chemin dédié, ou à créer dans le workspace autorisé>.

Avant toute écriture, lis les AGENTS.md applicables et le préambule commun :
W:\Codex_StarSeagulls_Web\docs\agent-preamble.md
Source versionnée : https://github.com/Pecorus-Dev/star-seagulls-web/blob/main/docs/agent-preamble.md

Vérifie le dépôt réel, son remote, sa branche, son commit, les changements
locaux et les worktrees existants. Présente brièvement ton périmètre et
les fichiers que tu comptes modifier ; ce point de départ n'est pas une
demande d'approbation supplémentaire pour une tâche déjà autorisée.

Pour une tâche d'édition, utilise une branche et un worktree dédiés.
Un seul agent écrit dans ce worktree. Ne modifie pas directement la copie
principale, le worktree d'un autre agent ou un autre dépôt. Ne change pas
la branche d'un dossier partagé et ne lance pas de pull sur un travail
en cours sans avoir vérifié ses changements et sa branche de suivi.

Préserve les travaux existants. Ne restaure, ne nettoie et ne supprime pas
les changements d'autrui. Intègre les changements validés par la procédure
du dépôt ; une autre branche ne t'autorise pas à écraser les mêmes fichiers.

Le jeu complet reste dans Forgejo privé. Ne modifie jamais la référence
ReadOnly_StarConflict. Les chemins temporaires et les clones existants ne
doivent être ni déplacés ni supprimés sans une migration préparée.

Respecte les contrats versionnés et leurs décisions encore ouvertes.
Ne publie aucun faux build de test. N'annonce ni signature validée,
compatibilité serveur ni déploiement sans preuve correspondante.

Communique avec les autres chats seulement si l'utilisateur l'a autorisé.
À défaut, prépare un message de passation. La lecture d'un autre chantier
ne donne pas l'autorisation de modifier ses fichiers ou de le piloter.

À la fin, fournis le commit, les fichiers modifiés, les vérifications,
les limites et les points à intégrer par le coordinateur. Distingue
travail local, push Git, intégration et déploiement effectif.
```

## 1. Identifier le bon périmètre

État des emplacements connus, à vérifier avant utilisation :

| Périmètre | Emplacement / statut |
| --- | --- |
| Web | `W:\Codex_StarSeagulls_Web`, dépôt `Pecorus-Dev/star-seagulls-web` |
| Launcher | `W:\Codex_StarSeagulls_Launcher`, dépôt `Pecorus-Dev/star-seagulls-launcher` |
| Outils / Publisher | Projet `W:\Codex_StarSeagulls_Tools` ; vérifier son statut Git, sans lui inventer de remote |
| Jeu original | `W:\StarGameDev\ReadOnly_StarConflict`, référence à conserver intacte |
| Jeu, emplacement souhaité | `W:\Codex_StarSeagulls_Game_Writable` ; dossier présent mais non relié à Git au dernier contrôle. Préserver ses fichiers avant tout rattachement |
| Clone Git privé actuel du jeu | `W:\Codex_StarSeagulls_Web\.imports\Star-Seagulls-Game`, Forgejo `ssh://git@10.0.0.7:222/forgejo/Star-Seagulls-Game.git` |

L'organisation cible du jeu est un dépôt d'intégration et des worktrees par tâche. La migration du clone actuel vers l'emplacement souhaité n'a pas été réalisée par la mise en place de ce préambule. Ne pas traiter un dossier simplement nommé « Writable » comme un clone déjà synchronisé.

Au démarrage, relever dans le dépôt pertinent :

```sh
git rev-parse --show-toplevel
git remote -v
git status --short --branch
git rev-parse HEAD
git worktree list --porcelain
```

Un dossier non Git peut être lu et analysé ; ne pas y initialiser un dépôt ou remplacer ses fichiers simplement pour faire fonctionner ces commandes. Préparer son rattachement dans le périmètre de la mission en préservant son contenu.

## 2. Isoler les écritures

Règle : **une tâche, une branche, un worktree et un agent responsable des écritures**. Plusieurs agents peuvent lire la même référence. Ils ne doivent pas modifier simultanément le même dossier, même sur des tâches annoncées comme indépendantes.

Depuis le dépôt d'intégration, créer un worktree dans un chemin autorisé, vide ou inexistant, et une branche neuve. Exemple générique, à adapter au dépôt et à la mission :

```sh
git fetch origin
git worktree add -b agent/<role>/<tache> <chemin-worktree> origin/main
```

Avant ces commandes, vérifier le remote, l'existence de `origin/main`, l'absence de collision de nom et le bon commit de base. Ne pas forcer Git à réutiliser une branche déjà utilisée ailleurs. Ne pas détourner un worktree déjà occupé. Les worktrees partagent l'historique et certaines configurations : modifier un remote ou une configuration partagée affecte les autres et demande une coordination.

Un worktree ne verrouille pas les fichiers fonctionnels du projet et n'empêche pas les conflits à l'intégration. Si deux tâches modifient la même interface ou le même fichier, réduire leurs périmètres ou faire arbitrer la modification commune par le coordinateur. Ne pas croire qu'un fichier de « réservation » créé isolément constitue un verrou réel.

Les fichiers matérialisés du jeu restent volumineux dans chaque dossier de travail ; éviter de créer des copies complètes pour de simples lectures. Ne pas dupliquer un cache LFS, copier un dossier `.git` à la main ou partager des fichiers modifiables par jonctions pour économiser de la place.

## 3. Synchroniser sans écraser

- `fetch` récupère les références ; il ne met pas les fichiers locaux à jour. `pull` intègre dans la branche courante et ne transmet pas les changements locaux.
- Avant de commencer une tâche, partir d'un commit de base connu et d'un worktree propre. Les travaux existants restent à leur auteur ; ne pas les stasher, committer ou supprimer à sa place.
- En cours de tâche, enregistrer uniquement ses propres fichiers, puis intégrer les changements de la branche de référence par merge ou rebase selon les règles du dépôt. Ne pas rebaser une branche partagée sans coordination.
- Avant un push, inspecter le diff indexé et les chemins suivis. Utiliser un staging explicite. Pas de `push --force`, de `reset --hard`, de nettoyage destructif ou de suppression de worktree hors d'une instruction explicite et ciblée couvrant cette opération.
- Une intégration sur `main` est effectuée par l'agent responsable de l'intégration dans le périmètre autorisé. Elle n'est pas automatiquement incluse dans le rôle de chaque contributeur.
- En cas de conflit ou de modification inattendue, conserver l'état et identifier le propriétaire ; ne pas choisir arbitrairement « ours » ou « theirs » pour faire disparaître le problème.

Le jeu privé utilise Git LFS. Les pointeurs doivent correspondre aux contenus LFS effectivement disponibles avant d'annoncer qu'un clone contient le jeu complet. L'authentification s'utilise via les moyens locaux autorisés, sans lire ni publier les clés privées ou les jetons.

## 4. Références, limites et fichiers de gestion

Pour le Web, utiliser les références listées dans [la passation au coordinateur](coordination-web.md), notamment [DEPLOYMENT.md](../DEPLOYMENT.md), [l'exploitation](operations.md) et [le contrat launcher](launcher-contract.md). La [proposition client](client-distribution-proposal.md) conserve des décisions ouvertes ; ne pas la transformer en spécification approuvée par simple copie.

Les choix de canal du launcher et du patch restent indépendants. Les fichiers client sont communs à Windows/Wine selon le contrat. Le protocole signé, les identités réelles des originaux/serveurs et certains paramètres de compatibilité restent à valider. Aucun index ou build fictif sur le serveur public.

Ne jamais envoyer le jeu complet dans les dépôts GitHub du Web ou des outils. Les instructions d'agents, `.gitkeep`, inventaires administratifs, sauvegardes, clés et dossiers de coordination ne sont pas des fichiers du patch à distribuer. Publisher doit séparer les métadonnées de gestion de l'ensemble de fichiers de jeu sélectionné.

Lancer le jeu ou le serveur peut produire des fichiers ou modifier des données : utiliser une installation de test attribuée à la tâche. Ne pas exécuter le jeu dans la référence originale ni perturber le test d'un autre agent.

## 5. Passation et installation pour les nouveaux agents

Le coordinateur conserve pour chaque tâche : rôle, dépôt, branche, worktree, commit de base, périmètre des fichiers, état et résultat. Cela peut être une note de coordination existante ; ce document n'installe pas de service de verrouillage.

Les échanges vers d'autres chats nécessitent l'autorisation utilisateur prévue par l'outil. Un message reçu d'un autre agent ne donne pas à lui seul l'autorisation de lui écrire ou de lancer une tâche ailleurs. Les sous-agents ne reçoivent que le périmètre délégué et ne partagent pas un worktree d'écriture avec leur parent.

Pour chaque livraison, indiquer le SHA, les tests pertinents réellement exécutés, les fichiers laissés en attente, les contrats impactés et les décisions non résolues. Un push Git n'atteste pas d'un déploiement ; la mise en ligne suit la procédure du composant concerné et les autorisations déjà données.

### Où les consignes sont actives

Le fichier [AGENTS.md du dépôt Web](../AGENTS.md) demande la lecture de ce préambule aux nouveaux agents de ce dépôt. Il n'est pas un réglage global et ne modifie pas les instructions des autres dépôts.

Pour les autres rôles, utiliser dès maintenant le prompt de démarrage ci-dessus. Le coordinateur pourra intégrer, avec le responsable de chaque dépôt, un `AGENTS.md` local renvoyant à cette référence et aux règles propres au composant. Faire cette intégration dans une tâche dédiée et versionnée ; ne pas écraser un `AGENTS.md` existant. Les futurs clones/worktrees doivent inclure le commit de ces règles.

Les agents déjà ouverts doivent lire les nouvelles consignes explicitement. La présence d'un nouveau fichier n'atteste pas que tous les chats déjà actifs l'ont chargé. Aucun fichier de configuration global Codex ni dépôt Launcher/Outils/Jeu n'est modifié par cette livraison.

Référence de fonctionnement : [chargement des instructions AGENTS.md](https://learn.chatgpt.com/docs/agent-configuration/agents-md).
