# Vérifications de la livraison locale

Compte rendu du 29 novembre 2026, Build Publisher Dev Neo. Base `04a7b329a015c159c74df95db1b38478ee2c23c3`, branche `agent/publisher/build-publisher`, worktree `W:\Codex_StarSeagulls_Tools\worktrees\build-publisher`. Aucun push, intégration, accès serveur ni publication réelle.

## Résultats exécutés

| Vérification | Résultat |
| --- | --- |
| `publisher/verify.ps1` | Réussite, code de sortie 0 |
| Compilation Release Core + Windows, SDK 8.0.101 | 0 erreur, 0 avertissement |
| Tests console du moteur | **64 contrôles réussis** |
| Smoke test de création/affichage/fermeture du formulaire | Réussite |
| Smoke test du parcours de session sur le formulaire | Réussite : chargement, analyse, liaison du rapport, activation des boutons, préparation et vérification du paquet |
| `dotnet publish … --no-self-contained --no-restore -o .publisher/app` | Réussite, dossier d'application locale produit |
| Parsing JSON du schéma de distribution | Réussite ; aucun validateur JSON Schema externe exécuté |
| `git diff --check` | Réussite |
| Inspection Windows par le skill computer-use | Fenêtre native ouverte et inspectée, champs/rapport/actions visibles, saisie du dépôt vérifiée, fenêtre refermée |

La dernière suite utilise `.publisher/tests-82b1b9dba13a4f2f8b1f033214269f4a`, entièrement synthétique et ignorée par Git. Le parcours GUI y produit `gui-packages/ui-fixture`, distinct des paquets de tests moteur. La version portable dépendante du runtime se trouve sous `.publisher/app/Publisher.Windows.exe` avec ses DLL et fichiers runtime : conserver le dossier entier.

Le pilote Windows n'a pas pu renseigner le sélecteur de fichier natif : `element … is not available in cached app state for Publisher.Windows.exe`, malgré une nouvelle observation. Aucune sélection n'a été annoncée comme réussie par ce pilote. Le dialogue a été annulé et l'application fermée. Le chargement JSON et les actions du formulaire ont été vérifiés par un smoke test intégré, avec une session synthétique et sans transfert. Le geste de sélection dans le dialogue reste à confirmer manuellement.

## Couverture des 64 contrôles

Sources : commit figé malgré fichiers de travail sales, origine Forgejo attendue, inventaire/taille/hash, qualification Steam manquante/incohérente, pointeurs LFS absents/altérés puis contenu effectif correct, streaming d'un gros blob et export d'une archive complète.

Sélection/paquet : exclusions d'administration, sauvegardes, comptes et variables joueur ; présence Solo/client ; différence non classée bloquante ; suppression d'original bloquante ; chemins Windows dangereux et collisions fichier/dossier/casse ; sortie dans le jeu interdite ; version locale immuable ; taille complète ; paquets altérés rejetés.

Historique/restauration : fichiers requis conservés entre versions pour installation directe/saut ; historique cumulatif de plusieurs empreintes ; restauration d'original compatible ; mauvaise sauvegarde refusée ; ajout connu et contrôlé retirable ; fichier local inconnu ou non possédé conflictuel ; répétition d'un retrait/restauration idempotente ; compteurs hors plage interopérable refusés ; nouvelle beta déconnectée de l'historique annoncée refusée.

Signature/publication simulée : P-256 valide et vecteur public versionné, payload altéré, mauvaise clé et mauvais keyId refusés ; métadonnées signées d'un autre canal rejetées ; approbation d'un autre paquet, adoption non prouvée et index expiré refusés ; interruption avant première annonce et lors d'une mise à jour, maintien de l'ancien index ; rapport privé jamais transféré ; concurrence d'index refusée ; révision rejouée/build descendant refusés ; contenu distant altéré refusé ; stable bloqué sans recette beta exacte ; promotion avec fichiers et signature beta inchangés et index signé pour stable ; recette d'une beta qui n'est plus annoncée refusée.

Ces contrôles testent le moteur et son transport local de simulation. Ils ne simulent pas un Steam authentique, un Launcher complet, le serveur localhost du jeu, un serveur multijoueur réel ou les ACL/commandes de l'hôte Nginx. L'adaptateur SSH/HTTPS de production est compilé et relu, sans connexion distante. Les décisions de restauration sont simulées, aucune installation de joueur n'est modifiée.

## Limites externes et suite de revue

Qualifier la baseline Steam réelle ; adopter le contrat avec Launcher/Web et tester les vecteurs croisés, l'installation transactionnelle et les transitions de canal ; organiser confiance/rotation/révocation/renouvellement et compatibilité serveur ; vérifier les accès Web et les prérequis SSH sur une cible de recette attribuée ; approuver un paquet beta réel puis réaliser sa recette via Launcher avant toute promotion. Les attestations locales exigées par l'application enregistrent les preuves des responsables ; elles ne remplacent pas ces actions.

Les [instructions de compilation/lancement](../publisher/README.md), [schémas/contrat proposé](publisher-contract-draft.md), [qualification Steam](publisher-steam-qualification.md) et [passations non envoyées](publisher-handoff.md) font partie de la revue. Aucun jeu complet, contenu de `.pak` privé, clé privée, approbation réelle ou donnée de compte n'est versionné.
