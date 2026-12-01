# Choisir les sources et préparer un paquet

## Parcours guidé

1. **Origine des sources** : deux groupes de boutons visibles, Forgejo ou Dossier local, indépendants pour la baseline et la version modifiée.
2. **Connexion** : uniquement si au moins une source utilise Forgejo. Les paramètres mémorisés sont affichés ; le bouton de connexion réutilise l'accès ou ouvre les paramètres si nécessaire. Connexion automatique lance la tentative à l'arrivée depuis l'origine, sans passer cet écran après réussite : Suivant reste explicite.
3. **Sélection des sources** : tags de baseline, publications et notes côté Forgejo ; dossiers, qualification et capture explicite côté local. Suivant vérifie puis fige les sources.
4. **Contenu du patch** : examiner et justifier chaque différence, classer les usages multijoueur/Solo et les exclusions.
5. **Version et notes** : version du paquet, notes préremplies si la version vient de Forgejo, historique précédent.
6. **Vérifier et préparer** : contrôler puis créer le paquet complet nécessaire à une installation ou un saut de versions.
7. **Publication et recette** : revue, beta explicite, recette via launcher et promotion stable soumises aux contrats et preuves nécessaires.

L'étape Connexion est masquée et ignorée en local/local ; le fil comporte alors six étapes numérotées à la suite. Les trois premiers écrans alimentent le contrôle des sources existant : une connexion réussie ne valide jamais à elle seule une baseline ou une publication.

Les paramètres Forgejo et le cache Git sont verrouillés dès la sélection des sources. Le bouton **Précédent — Connexion** permet de les déverrouiller ; en local, **Précédent — Origine des sources** renvoie au choix des origines. Ce retour invalide les sources et les calculs suivants sans supprimer les anciens paquets. Les paramètres d'affichage restent accessibles. Un retour arrière ne lance pas de connexion automatiquement : utilisez Se connecter ou Suivant après avoir revu les paramètres.

Le choix Connexion automatique est mémorisé sur ce poste dans forgejo-preferences.json et accessible aussi depuis les paramètres de connexion, avant validation. Les autorisations restent exclusivement dans le Gestionnaire d'informations d'identification Windows. Une erreur ou une annulation maintient le blocage de la suite.

Les deux origines sont Forgejo par défaut et partagent une seule connexion. Chaque bloc propose aussi **Dossier local**. Les quatre combinaisons sont prises en charge pour la préparation : Forgejo/Forgejo, Forgejo/local, local/Forgejo et local/local.

Le chargement initial des choix est inclus dans la connexion : aucun premier clic sur Actualiser n’est requis. Les tags et publications restent à sélectionner explicitement. Le bouton Actualiser sert aux rafraîchissements ultérieurs.

Une source Forgejo requiert une liste actualisée, un tag de baseline ou une publication selon son rôle, et les véritables contenus Git/LFS. Les choix distants restent grisés tant qu'ils ne sont pas disponibles. Lorsque les deux sources sont locales, le bouton de connexion est désactivé et aucune API, commande Git ou récupération LFS n'est nécessaire pour préparer le paquet.

## Dossiers locaux et instantanés

Le dossier choisi est une arborescence complète contenant win64/game.exe, pas un répertoire de quelques modifications ni un simple document JSON. Publisher ne lance pas cet exécutable. Les archives .pak modifiées restent des fichiers complets ; aucune extraction ou reconstruction de leurs membres n'est effectuée.

La case de confirmation locale autorise explicitement la capture des dossiers choisis, y compris leurs modifications non committées si ce sont des dossiers de travail. Publisher ne choisit jamais silencieusement le client actif. Il lit les sources sans les modifier et capture les fichiers admis dans un espace privé distinct, par défaut sous LocalApplicationData/StarSeagullsPublisher/source-snapshots. Cet espace doit rester hors de Git et des installations du jeu.

Les objets sont adressés par SHA-256 et les fichiers identiques ne sont conservés qu'une seule fois dans cet espace. Les reçus d'instantanés sont liés à l'inventaire trié des chemins, tailles et empreintes. L'identité locale est **local-sha256:<empreinte-inventaire>**, jamais un faux commit Git. Avant validation du reçu, les fichiers sont relus pour détecter les changements survenus pendant la capture. Les liens/jonctions, collisions de chemins et pointeurs Git LFS sans leur contenu sont refusés.

Les dossiers .git, .publisher, sauvegardes, comptes, bases de données, journaux, secrets et fichiers administratifs sont exclus avant copie. Les autres fichiers, notamment les réglages personnels non exclus automatiquement, restent à classer explicitement ; une différence non classée bloque la suite. Les contrôles et les sorties finales relisent les empreintes des objets privés pour détecter une altération.

Les changements ultérieurs du dossier de travail ne modifient pas un instantané validé. Pour utiliser ces nouveaux changements, revenir à la première étape et relancer la capture. Changer une origine ou un chemin invalide les calculs suivants et désélectionne tout paquet courant, en conservant les anciens paquets pour revue. Les captures incomplètes et objets déjà copiés ne sont pas supprimés automatiquement ; aucun nettoyage/reset des sources n'est effectué.

## Qualification d'une baseline locale

Une baseline locale doit être qualifiée pour son propre inventaire. Le justificatif utilise les champs SteamQualification habituels, avec **commit = local-sha256:<inventorySha256>**. Le [schéma local](local-qualification.schema.json) décrit ce format ; le logiciel vérifie aussi l'égalité effective entre l'identité, l'inventaire et les fichiers capturés, l'AppID Star Conflict, les numéros, la provenance, le responsable et la date.

Le bouton **Exporter l'inventaire pour qualification…** aide à obtenir l'identité et les empreintes exactes ; son document porte explicitement l'état NON QUALIFIÉ et ne constitue pas une attestation Steam. Le logiciel ne fabrique aucun build, preuve indépendante ou approbation. La qualification doit être établie par une acquisition/procédure contrôlée.

Placer le justificatif hors du dossier original, ou sous .publisher afin qu'il soit exclu du contenu qu'il qualifie. Le placer dans les fichiers admis de son propre inventaire créerait une dépendance circulaire et est refusé. Un justificatif lié à un commit Git ne devient pas automatiquement un justificatif local : les identités et, lorsque des métadonnées administratives sont versionnées, les périmètres d'inventaire peuvent différer.

Pour une baseline Forgejo, la [qualification versionnée du dépôt](repository-qualification.md) ou un justificatif externe contrôlé reste utilisable, même si la version modifiée est locale. Une version modifiée Forgejo garde sa publication et ses notes, même si la baseline est locale. Aucun export Git Builder n'est imposé.

## Provenance et compatibilité de publication

Le parcours Forgejo/Forgejo conserve le format existant **star-seagulls.publisher-draft/1**. Les paquets ayant au moins une source locale utilisent **star-seagulls.publisher-local-draft/1** et un champ sources :

- baseline et candidate portent chacun kind (forgejo ou local), identity et inventorySha256 ;
- les identités Forgejo sont de vrais commits ; les identités locales sont les empreintes explicites des instantanés ;
- les chemins privés de stockage ne sont pas ajoutés à ce champ de provenance ;
- le paquet garde le manifeste, les notes et uniquement les fichiers modifiés admis, plus les retraits/restaurations décrits par le moteur.

**Les paquets locaux/mixtes sont préparables et vérifiables pour revue ; leur publication est bloquée dans cette version.** Leur format de provenance doit être adopté et testé avec les responsables Launcher/Web avant annonce publique. L'interface désactive beta/stable pour ces paquets et le moteur refuse également tout transfert. Ils ne sont jamais présentés comme des publications intégralement issues de Git. Modifier leur schéma pour les faire passer pour un ancien paquet Git ne rend pas les identités locales valides.

Le changement de baseline, y compris le passage d'une identité Git à une identité locale, exige de qualifier l'historique/restauration correspondant. Le moteur conserve son blocage sur les historiques incompatibles. Les essais réels du jeu et du launcher restent distincts des tests synthétiques du logiciel.

## Sauvegarde et vérification

Le brouillon version 3 conserve les origines, chemins et choix. À la réouverture, les confirmations et états de vérification ne sont pas réutilisés ; les sources doivent être validées à nouveau. Une préparation interrompue pendant la sélection revient à Connexion si Forgejo est nécessaire, en conservant les choix. En mode entièrement local, elle retrouve la sélection et demande une nouvelle confirmation de capture. Les anciennes préparations restent compatibles avec les contrôles du moteur, en conservant notes, classement et anciens paquets sans les déclarer automatiquement revalidés.

Les fixtures couvrent les quatre combinaisons, la préparation client/Solo, l'absence de réseau en local, la capture explicite, la réutilisation des objets, les exclusions, les changements après capture, l'altération d'objets, l'annulation, les pointeurs LFS manquants, la qualification incorrecte, la protection des répertoires et le refus de publication sans contrat adopté. Les parcours Windows sont exercés aux six tailles proposées avec sauvegarde/reprise et invalidation après changement d'origine. Les fichiers de jeu des fixtures sont synthétiques et aucun jeu/serveur n'est lancé.


## Détails techniques et dépannage (facultatif)

Ce volet reste fermé par défaut. Dans le parcours Forgejo normal, aucun de ces champs n'est à remplir : Publisher retrouve les commits et recherche la qualification dans le dépôt.

| Élément | Utilité |
| --- | --- |
| Cache Git | Copie locale utilisée pour lire les commits et les contenus Git LFS. Ce dossier n'est pas le paquet distribué. |
| Identités baseline/version | Commits exacts servant à tracer et figer les deux sources ; champs en lecture seule. |
| Qualification retenue | Justificatif reliant l'original Steam à son inventaire. Son chemin est renseigné lorsque le contrôle la retrouve. |
| Instantanés privés | Stockage des captures immuables des dossiers locaux, hors Git ; utile aux sources locales/mixtes. |
| Importer une référence externe | Charger un justificatif d'entrée préparé séparément, optionnel. |
| Importer un justificatif Steam | Fournir exceptionnellement la preuve contrôlée d'une baseline Git quand elle n'est pas versionnée. |
| Utiliser la qualification du dépôt | Revenir à la recherche automatique après avoir choisi un justificatif externe. |
| Revoir un tag déplacé | Réexaminer explicitement une publication dont le tag a changé ; aucune acceptation silencieuse du nouveau commit. |

Un champ vide avant vérification ne signifie pas qu'il faut le saisir manuellement. Si une preuve obligatoire manque, le contrôle bloque la suite et l'indique.
