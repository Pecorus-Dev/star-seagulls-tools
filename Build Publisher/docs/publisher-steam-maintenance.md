# Assistant de mise à jour de la base Steam

Accessible depuis **Préparation → Mettre à jour la base Steam…** dans l'application Windows Publisher. Cette fonction maintient les originaux privés et prépare leur adaptation au jeu modifié ; la préparation/publication du patch joueur reste un parcours distinct.

## 1. Examiner l'original

Choisir le dépôt privé du jeu, le dossier d'une nouvelle acquisition Steam propre et un espace privé distinct pour les opérations. Le client actif n'est jamais utilisé comme dossier de sortie. Un dossier contenant .git est refusé comme acquisition Steam. Le dossier doit contenir win64/game.exe ; les métadonnées sont détectées soit dans steamapps/appmanifest_212070.acf à l'intérieur de la copie, soit à leur emplacement habituel dans une bibliothèque Steam steamapps/common/<jeu>. Dans ce dernier cas, installdir doit correspondre au dossier choisi.

L'assistant vérifie l'origin attendu, récupère les pointes distantes upstream/steam et main dans des références Publisher, fige leurs commits et refuse une baseline/steam-<build> déjà utilisée. Il calcule chemins, tailles et SHA-256, puis présente les ajouts, remplacements, retraits et exclusions. Il refuse les chemins dangereux et les liens/jonctions. Les fichiers de gestion existants restent préservés ; les sauvegardes, comptes, données personnelles et éléments administratifs de l'acquisition sont exclus. Examiner particulièrement les suppressions et toute différence inexpliquée.

Les chemins et leurs sélecteurs sont figés après analyse. « Modifier les sources » invalide le rapport tant qu'aucun import n'a été enregistré. Une acquisition modifiée entre analyse et import est refusée après relecture de son inventaire. La lecture des métadonnées et le calcul des empreintes ne certifient pas seuls l'origine Steam : le responsable indique la provenance et confirme une acquisition/vérification Steam contrôlée.

## 2. Enregistrer et publier la baseline

Après revue du rapport précis, renseigner responsable et provenance, puis approuver l'enregistrement local. L'import utilise une branche publisher/import-steam-<build>-<id> et un worktree sparse propre à l'opération. Il réutilise l'index Git existant et traite les changements par flux avec les filtres Git/LFS. Il n'extrait pas une nouvelle copie complète du jeu. Il conserve les métadonnées de gestion, applique uniquement les changements examinés et vérifie que le commit final correspond aux fichiers acquis. Une preuve d'acquisition est enregistrée sous .publisher/steam-imports/ dans le dépôt privé.

L'assistant génère automatiquement le fichier **steam-qualification-<id>.json**, lié au commit, à l'inventaire effectif, au build et aux manifestes de dépôts ainsi qu'à la provenance confirmée. Ce justificatif reste dans l'espace privé de l'opération, avec son journal ; il n'est pas placé dans la baseline elle-même pour éviter une empreinte qui dépendrait de son propre contenu. Conserver ces fichiers et les transmettre par un moyen privé contrôlé si un autre poste doit préparer le patch. Le fichier peut être chargé comme preuve Steam dans le parcours de préparation existant.

Une seconde approbation, portant sur le commit importé affiché, autorise la publication sur Forgejo privé : transfert LFS explicite, puis push atomique du commit vers upstream/steam et du nouveau tag baseline/steam-<build>. Le succès ne dépend pas de la présence d'un hook pre-push. Une évolution concurrente, un tag déjà utilisé ou une branche upstream ouverte ailleurs bloque l'action. Aucun push forcé ni déplacement d'un ancien tag. La branche locale upstream n'avance que par contrôle de son ancien commit et lorsqu'aucun worktree ne l'utilise.

Une erreur de transfert n'annonce pas une baseline incomplète. Les nouveaux objets LFS éventuellement transférés avant un refus des références peuvent rester sur le serveur privé sans nouvelle annonce. Une reprise relit les références pour reconnaître un envoi déjà réussi plutôt que le répéter aveuglément.

## 3. Préparer l'adaptation

Après publication de la baseline, l'assistant crée integration/steam-<build>-<id> depuis le main figé et un dossier complet de travail/test isolé. Il contrôle l'espace disponible et fusionne le nouvel original sans créer automatiquement le commit de fusion. Le client actif, ses modifications non committées et ses fichiers non suivis restent inchangés.

Les conflits sont affichés. Résoudre les fichiers dans ce dossier avec les outils appropriés, en particulier pour les .pak : aucun contenu « ours » ou « Steam » n'est choisi automatiquement. « Enregistrer les résolutions et contrôler l'état » indexe uniquement les chemins signalés, refuse les marqueurs de conflit texte encore présents et exige l'examen des autres modifications suivies non indexées. Les fichiers non suivis produits par les tests ne sont pas ajoutés globalement.

## 4. Recette et envoi

Après contrôle de l'arbre exact, réaliser les essais sur l'installation de test attribuée. Le responsable atteste client, multijoueur et Solo, avec observations. Le commit d'adaptation n'est créé que si l'état Git correspond encore à celui contrôlé. Les cases ne lancent pas le jeu et ne constituent pas une recette automatique. Si des essais modifient des fichiers suivis, examiner ces effets avant validation.

Une approbation séparée permet l'envoi de cette adaptation sur sa branche d'intégration privée, après transfert des contenus LFS et contrôle de main distant. **main n'est pas modifié par l'assistant** : le responsable d'intégration doit revoir et intégrer la branche, puis créer la publication interne destinée à Publisher. La qualification de la nouvelle base ne prouve pas sa compatibilité avec un ancien paquet joueur. Le contrat Launcher/Web, les migrations de baseline et l'extension des builds supportés restent des sujets distincts à adopter et tester.

## Conservation et reprise

Le journal steam-operation-<id>.json et le fichier de qualification sont enregistrés dans l'espace privé choisi. « Reprendre une opération… » permet de retrouver un import enregistré, sa publication et sa branche d'adaptation. Les actions vérifient l'appartenance du worktree au dépôt, son nom de branche et les références attendues. Un verrou d'opération évite deux actions simultanées sur le même espace. La reprise n'atteste aucun nouvel essai.

En cas d'arrêt avant la fin d'un import, le worktree et le journal partiel restent conservés : aucun nettoyage/reset automatique. Si le commit n'a pas été finalisé, le responsable doit examiner cet espace avant d'engager une nouvelle opération ; cette version ne reprend pas une copie de fichier à mi-flux. Si une intégration ou une référence a été modifiée extérieurement, l'assistant bloque plutôt que de réécrire l'historique.

Les espaces d'opération ne sont pas supprimés automatiquement. Ils doivent être situés hors de tout dépôt Git, notamment hors du dépôt public Tools. Un import sparse est peu volumineux ; l'adaptation matérialise le jeu complet et le cache LFS conserve les nouvelles versions de fichiers binaires. Prévoir l'espace disque et un dossier approprié pour l'adaptation. Git et Git LFS doivent être installés ; l'authentification Git SSH déjà configurée dans le dépôt est conservée, indépendamment de l'accès API utilisé pour consulter les publications.

## Vérification de livraison

Les fixtures sont entièrement synthétiques, privées et isolées : vrais dépôts Git locaux, vrais filtres et transferts LFS vers un dépôt bare local, acquisition fictive et exécutables inertes jamais lancés. Les tests couvrent source modifiée après analyse, mauvais rapport approuvé, provenance absente, exclusions, retraits, import sans copie complète, qualification sans auto-référence, refus atomique de transfert, tag immuable, transfert LFS sans hook, conflit réel et résolution explicite, recette partielle/refusée, arbre de recette modifié, reprise du journal et préservation de main ainsi que des fichiers locaux modifiés/non suivis. La suite comprend 202 contrôles. Le formulaire Windows comporte quatre étapes et fait l'objet de smoke tests avec captures de l'accueil, de la baseline et de la recette. Les worktrees synthétiques de maintenance sont conservés dans un dossier temporaire privé, hors Git.

Aucun original réel, aucune branche du jeu réel et aucun serveur ne sont modifiés pendant ces tests. Aucun paquet beta/stable n'est publié. La recette sur un véritable nouveau build Steam reste à effectuer lors d'une opération attribuée et approuvée par le mainteneur.
