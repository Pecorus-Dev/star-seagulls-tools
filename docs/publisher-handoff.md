# Livraison Build Publisher Dev Neo

Développement local démarré après autorisation explicite du mainteneur, plan canonique lu via Pages le 29 novembre 2026. Base Tools : `04a7b329a015c159c74df95db1b38478ee2c23c3`. Branche : `agent/publisher/build-publisher`. Worktree attribué : `W:\Codex_StarSeagulls_Tools\worktrees\build-publisher`. Un seul écrivain, aucun autre worktree modifié. Les travaux `tools-repository-reference`, traduction et règles partagées sont préservés.

Livrables : application Windows native, moteur indépendant, tests synthétiques privés, transport SSH/HTTPS conditionné, proposition de contrat et méthode de qualification Steam. Voir [instructions](../publisher/README.md), [contrat draft](publisher-contract-draft.md), [qualification](publisher-steam-qualification.md). Les fichiers de référence Web ont été lus depuis leur copie locale ; cette lecture n'atteste pas de leur déploiement actuel.

Le [compte rendu de vérification](publisher-validation.md) détaille les 64 contrôles réussis, le parcours du formulaire, la compilation et les limites du contrôle visuel. Le commit de livraison se relève avec `git rev-parse HEAD` dans ce worktree ; il est communiqué dans le message de livraison.

Évolution ultérieure demandée et validée : [parcours guidé avec sauvegarde automatique](publisher-guided-workflow.md), fondé sur ce commit, avec 95 contrôles, actualisation des références Forgejo et détection des métadonnées Steam. Ce document décrit l'état actuel de l'interface ; le compte rendu initial reste l'historique de la première livraison.

## Passation à Launcher Dev (préparée, non envoyée)

Examiner/adopter ou corriger les schémas draft, l'enveloppe P-256 P1363 et les octets exacts signés. Implémenter le consommateur HTTPS et la chaîne index → manifeste/notes/payload, trust store, compteurs/expiration et limites JSON. Valider l'historique cumulatif/les règles de propriété, restauration, conflit local et rollback transactionnel. La V1 Publisher refuse les suppressions d'originaux, migrations Steam et retours de build ; une évolution exige un contrat coordonné. Le README Launcher 0.1.8 ne prouve pas de consommateur de paquets Web opérationnel.

Le paquet contient les usages client/Solo et l'état complet. Exemple de règles à qualifier dans le jeu réel : `data/strings.pak`, `data/ui/scripts/windows/gold2creditswnd.lua`, `cloud/data/special_values.xml`. Aucun export de ces fichiers privés n'a été réalisé ici ; le seul diff global de la copie de test n'est jamais une sélection de paquet. Les chantiers crédits et traductions restent à leurs responsables.

## Passation à Web Dev (préparée, non envoyée)

Routes respectées : `/updates/client/{beta|stable}/latest.json`, `/updates/client/versions/{version}/`. Examiner l'ajout du sous-dossier `payload/`, du sidecar `manifest.signature.json` et l'enveloppe proposée, sans les considérer comme adoptés. Le lecteur public launcher historique n'est pas changé. Le transport emploie SSH vers `coredockerusr@10.0.0.20`, racine `/srv/starseagulls/public/updates/client`, création exclusive par `ln -T`, hash hôte/HTTPS, verrou `flock` et renommage de l'index en dernier. Vérifier commandes GNU disponibles, ACL et clés hôte avec l'administrateur. L'accès documenté n'a pas été testé par cette livraison ; aucun transfert réel n'a été effectué.

## Préconditions du mainteneur

- Qualifier le build Steam réel et la propreté de la baseline sur acquisition contrôlée ; aucun identifiant réel n'est inventé ou certifié ici.
- Faire adopter les schémas/signatures/restaurations, organiser clés/révocation/rotation/renouvellement et identité de compatibilité serveur. Le hash de compatibilité dans l'index exige un véritable document authentifié géré avec les responsables ; l'outil ne crée aucun faux serveur compatible.
- Réaliser les tests croisés Launcher/Web puis fournir preuves d'adoption et clé opérationnelle protégée hors Git/paquets/site/logs. Les documents locaux sont des attestations de responsables, pas une preuve automatique d'adoption.
- Approuver le SHA-256 du paquet beta concret avant tout transfert réel, puis faire la recette de ce paquet via Launcher : multijoueur, Solo, installation initiale, saut de versions, retraits/restaurations et interruption. Toute correction → nouvelle beta.
- Approuver ensuite la promotion stable du contenu inchangé. La confirmation de développement n'autorise aucune de ces publications.

## Limites de la livraison locale

Aucun accès au serveur Web, signature opérationnelle, qualification Steam réelle ni recette du jeu par Launcher n'est annoncé comme vérifié. Le simulateur valide l'ordre/les invariants de publication ; l'adaptateur SSH/HTTPS est compilé et ses paramètres sont relus, mais son intégration distante exige une recette isolée attribuée avant production. L'application dépend du runtime Windows Desktop .NET 8. Les inventaires se font sur tous les objets des commits, en streaming pour les gros blobs ; les snapshots restent des métadonnées en mémoire. Il n'y a pas de déduplication/delta binaire ni d'annulation d'inventaire à mi-blob en V1. Une tentative de transfert peut être annulée à la fermeture ; son journal doit être réconcilié après toute annonce incertaine.

L'état Git local est distinct d'un push, d'une intégration sur `main` et d'un déploiement. Cette livraison ne pousse ni n'intègre ni ne publie automatiquement. Aucun message envoyé à un autre chat.
