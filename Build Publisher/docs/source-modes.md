# Choisir les sources et préparer un paquet

## Parcours guidé

1. **Origine des sources** : deux groupes de boutons visibles, Forgejo ou Dossier local, indépendants pour la baseline et la version modifiée.
2. **Sélection des sources** : si Forgejo est nécessaire, connexion en arrière-plan ou fenêtre d’identifiants si nécessaire ; choix du dépôt avant les versions. **Valider** vérifie son identité puis charge baselines et publications. Les listes de versions restent grisées jusque-là. **Mémoriser ce dépôt par défaut** permet sa validation et son chargement automatiques lors des préparations suivantes. Les tags et publications ne sont jamais sélectionnés arbitrairement.
3. **Contenu du patch** : examiner les différences, inclure ou exclure les fichiers du patch complet client et serveur local, avec exclusions protégées.
4. **Version et notes** : version du paquet, notes préremplies si la version vient de Forgejo, historique précédent.
5. **Vérifier et préparer** : contrôler puis créer le paquet complet nécessaire à une installation ou un saut de versions.
6. **Publication et recette** : revue, beta explicite, recette via launcher et promotion stable soumises aux contrats et preuves nécessaires.

La connexion ne constitue plus une étape. Sa fenêtre est également accessible dans Paramètres → Connexions → Forgejo. Les options de mémorisation de l’accès et du dépôt sont distinctes et enregistrées à la validation du dépôt ; les secrets restent dans le stockage Windows. Un accès manquant ou refusé demande les identifiants ; une panne réseau conserve la page et permet de réessayer. Les journaux et la barre d’activité restent visibles dans la fenêtre principale.

Les paramètres et le dépôt sont verrouillés après gel des sources. Revenir à **Sélection des sources** permet de les modifier, ce qui invalide les calculs suivants sans supprimer les anciens paquets. Un changement de dépôt efface les anciennes sélections distantes ; actualiser le même dépôt conserve les choix compatibles mais impose de revérifier leurs contenus. Précédent et Suivant gardent leurs libellés constants.

Les deux origines Forgejo partagent un dépôt et une connexion. Les quatre combinaisons Forgejo/Forgejo, Forgejo/local, local/Forgejo et local/local sont prises en charge pour la préparation. Les sélecteurs locaux ne dépendent pas de la connexion. En local/local, la section dépôt disparaît et aucune API, commande Git ou récupération LFS n’est requise.

Une source Forgejo requiert une liste actualisée, un tag de baseline ou une publication selon son rôle, et les véritables contenus Git/LFS. Les validations des sources restent distinctes de la validation du dépôt.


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

Le brouillon version 3 conserve les origines, chemins et choix. À la réouverture, les confirmations et états de vérification ne sont pas réutilisés ; les sources doivent être validées à nouveau. Une préparation interrompue pendant la sélection revient à Sélection des sources, en conservant les choix et en demandant une nouvelle validation du dépôt si Forgejo est nécessaire. En mode entièrement local, elle retrouve la sélection et demande une nouvelle confirmation de capture. Les anciennes préparations restent compatibles avec les contrôles du moteur, en conservant notes, classement et anciens paquets sans les déclarer automatiquement revalidés.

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

Le bloc **Dépôt cible** présente la liste et **Mémoriser** sur la première ligne, **Changer de cible** en bas à gauche et **Valider** en bas à droite. Après validation, la liste, la mémorisation et Valider sont grisés. **Changer de cible** déverrouille le choix et relit les dépôts ; cette action attend la validation explicite de la nouvelle cible, qui charge aussi ses versions. La validation automatique du défaut reste réservée au chargement initial.

L’état Forgejo reste affiché dans la barre des menus : connecté en vert, déconnecté en rouge. Le bloc Détails des références est retiré ; le nombre de baselines figure à gauche de Baseline et son aide à droite. Les erreurs bloquantes restent affichées et journalisées.

**Changer de cible** déverrouille le choix et relit les dépôts ; Valider charge automatiquement les versions de la nouvelle cible. **Actualiser** conserve la cible verrouillée et relit seulement ses publications et références Git, en parallèle, sans requête de liste des dépôts ni nouvelle lecture de leur identité. Un échec conserve la cible mais bloque les versions et permet de réessayer.
La cible Forgejo est celle choisie par le mainteneur, sans nom de dépôt imposé. Sa validation contrôle la cohérence entre le choix, la réponse API et l’adresse Git annoncée. Si le cache configuré correspond à cette cible, il est réutilisé ; sinon Publisher crée un cache bare privé distinct sous le profil de préparation (`repository-caches/`), sans modifier le remote ou les fichiers du clone initial. Une route SSH connue du même serveur est conservée pour respecter les redirections de ports ; les chemins des dépôts restent ceux de la cible. Aucun checkout du jeu actif n’est effectué.

Les baselines (`baseline/`) et publications restent requises pour continuer : leur absence vide les sélecteurs au lieu de déclarer le dépôt incorrect. Les commits et contenus LFS sont vérifiés contre l’origine de la cible choisie. Le format de préparation normal conserve cette origine dans le manifeste ; le profil de publication Web/Launcher Star Seagulls reste réservé à son dépôt. Les anciens formats de qualification/import et d’essai privé restent propres à ce profil ; cette évolution ne déclare pas une prise en charge universelle des contrats de distribution.

Le titre de la référence originale suit la présentation des publications : « Original de référence — 1 baseline trouvée », ou le pluriel correspondant, avec l’aide à droite.
Les blocs de préparation partagent les mêmes titres sur bordure, marges et espacements intérieurs. La référence originale et la version à distribuer ont la même largeur et le même décalage entre le titre et leur sélecteur. La zone de travail est centrée horizontalement et limitée à une largeur de lecture adaptée au zoom/DPI, y compris pour les étapes Contenu, Version, Rapport et Paquet. La navigation et le journal restent hors de cette zone. Les aides redondantes de Sélection des sources et Original de référence, ainsi que le message technique Choix modifiés, sont retirés de l’affichage.

La confirmation Notes du paquet protège le texte déjà présent lorsqu’une autre publication est choisie : remplacer, conserver ou annuler la sélection. Elle ne s’affiche pas pour des notes identiques à celles de la publication choisie, même avec des retours de ligne Windows/Forgejo différents. Des notes réellement différentes restent protégées ; le message ne présume plus qu’elles ont nécessairement été saisies manuellement.