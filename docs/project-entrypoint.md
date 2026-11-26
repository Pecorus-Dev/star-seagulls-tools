# Entrée du projet Tools dans Codex

Le projet local est ouvert dans `W:\Codex_StarSeagulls_Tools`, tandis que le dépôt Git se trouve dans son sous-dossier `star-seagulls-tools`. Les règles versionnées sont dans le [AGENTS.md du dépôt](../AGENTS.md).

Un fichier local `W:\Codex_StarSeagulls_Tools\AGENTS.md` sert de point d'entrée aux agents démarrés dans le dossier parent. Il ne transforme pas ce dossier en dépôt et ne doit pas servir à ajouter les recherches ou worktrees en bloc à Git.

Contenu de ce point d'entrée local :

```text
# Star Seagulls Tools — entrée du projet local

Le dépôt Git de ce projet est W:\Codex_StarSeagulls_Tools\star-seagulls-tools.
Le dossier courant est son parent, pas un dépôt Git.

Avant toute modification, lire :
- W:\Codex_StarSeagulls_Tools\star-seagulls-tools\AGENTS.md
- W:\Codex_StarSeagulls_Web\docs\agent-preamble.md

Ne pas initialiser le dossier parent comme dépôt ni y ajouter globalement
les recherches, téléchargements et worktrees. Préserver les travaux existants.
Les tâches d'édition utilisent une branche et un worktree du dépôt Tools.
Ne pas modifier la copie d'intégration ou le worktree d'un autre agent.
```

Le point d'entrée est installé localement sur ce poste. Sur un autre poste ou après déplacement du projet, le recréer en adaptant les chemins ; ne pas écraser une consigne locale existante. Dans un nouveau clone ou worktree ouvert directement sur la racine Git, le `AGENTS.md` versionné du dépôt fournit les règles sans ce relais parent.

Les agents déjà ouverts doivent relire explicitement les consignes. Les worktrees de branches antérieures conservent leur état : leur responsable intègre le commit des règles ou lit la référence commune, sans réinitialiser son travail.
