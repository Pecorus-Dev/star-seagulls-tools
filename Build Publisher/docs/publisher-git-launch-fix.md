# Correction du lancement Git depuis l'Explorateur

Le 30 novembre 2026, le mainteneur a signalé une erreur au bouton « Actualiser depuis Forgejo » : Windows ne pouvait pas démarrer le processus `git`. Le dossier `W:\Codex_StarSeagulls_Game_Writable` existe ; le code lançait Git par son nom court, dépendant du PATH. Le poste fournit Git via le runtime local de Codex, dont le chemin n'est pas nécessairement hérité par une application ouverte depuis l'Explorateur.

Base : `22935ef5f0f2c08afdda1890478b5b1757941258`, branche `agent/publisher/build-publisher`, worktree dédié inchangé. La correction ajoute un résolveur de Git/OpenSSH, un script de préparation du dossier d'application et des tests de non-régression. Aucun clone, fichier de jeu ou configuration globale n'est modifié pour résoudre ce problème.

Le script `Build Publisher/publish.ps1` détecte les exécutables disponibles lors de la préparation et écrit leurs chemins absolus dans `publisher-tools.json`, à conserver avec l'application. Le résolveur accepte cette configuration, le PATH à entrées absolues et les emplacements Git habituels. Une indication devenue obsolète peut être remplacée par une installation disponible. Le processus Git reçoit seulement les dossiers de ses outils auxiliaires ; le PATH du parent et celui de Windows restent inchangés. Git n'est pas recherché implicitement dans le répertoire de jeu. Un dossier de clone absent et un Git absent produisent des messages distincts.

Les appels Git de lecture, d'actualisation et de LFS passent par le même démarrage corrigé. OpenSSH utilise lui aussi un chemin absolu, y compris dans le réglage SSH des commandes Git. La vérification de clé hôte et le mode sans interaction restent actifs. Aucun contrôle SSH/HTTPS n'est désactivé.

La suite comprend **106 contrôles**, dont un lancement réel de Git avec le PATH du processus de test vidé, puis un lancement OpenSSH `-V` sans connexion réseau. Elle vérifie aussi les indications périmées, les dossiers d'installation de repli, le refus des entrées PATH relatives, les erreurs lisibles et la conservation du PATH parent. Les tests de mise à jour Git utilisent toujours uniquement un dépôt bare synthétique local. Les smoke tests Windows du formulaire restent exécutés par `verify.ps1`.

Le dossier corrigé est préparé séparément sous `.publisher/app-git-fix` pour préserver l'application que le mainteneur a ouverte. Un smoke test de ce dossier avec PATH vidé et une session synthétique complète vérifie le démarrage par chemin absolu. L'ancien processus utilisateur n'est pas fermé par l'agent. Pour utiliser le correctif, fermer l'ancienne fenêtre puis ouvrir le nouvel exécutable en conservant son dossier complet.

Cette recette ne prouve ni un accès Forgejo réel, ni la présence de Git LFS sur le poste, ni les accès de publication Web. Elle corrige la recherche des exécutables. La vérification des contenus LFS, la qualification Steam et les validations de publication restent requises.
