# Build Publisher — Windows local

La [session et la reprise des brouillons](docs/workspace-continuity.md) comprennent
la vérification des accès mémorisés dès le lancement, l’enregistrement des champs
pendant la saisie et le retour direct à l’étape sauvegardée après contrôle des
sources figées. Le bouton Enregistrer est placé en bas près de la navigation.

Une [première interface Web locale](docs/local-web-interface.md) est disponible dans
`Publisher.Web`, en complément de l'interface Windows historique décrite ci-dessous.
`./publish-web.ps1` produit `Publisher.Web.exe` : navigateur local, icône Windows
pour rouvrir/quitter, brouillon séparé, lecture de 90 à 200 %, journal redimensionnable
et préparation via le moteur existant. Fermer l'onglet laisse le programme actif ;
Quitter l'arrête. La [publication Forgejo et la distribution signée](docs/web-publication.md)
sont accessibles depuis l'écran final, avec contrôle et confirmation séparés. L'ancien programme et son brouillon restent
intacts. Voir le document lié pour les prérequis, commandes, essais et limites.

Le parcours Forgejo de cette interface utilise désormais **API, Git et LFS par
HTTP(S), avec le même compte ou jeton**, sans OpenSSH ni clé SSH. Git/LFS restent
embarqués. Les sections historiques Windows ci-dessous ne décrivent pas ce nouveau
transport Web.
Le panneau d'accès distingue maintenant les jetons de **lecture des sources**
et d'**écriture des patchs**, avec mémorisation Windows indépendante et jeton
par défaut. La vérification d'accès seule ne publie rien ; l'envoi exige une confirmation du paquet précis.
Les erreurs réseau, authentification, droits, délai et certificat sont séparées.

La [connexion Forgejo](docs/forgejo-connection-step.md) est intégrée au fil d'Ariane, avec choix du dépôt par liste API, propriétaire automatique, jeton visible et mémorisation facultative. Les sources affichent le nombre de publications et la date du dernier rafraîchissement ; les journaux identifient le patch par son tag.

La [baseline sélectionnée est considérée valide en amont](docs/publisher-reference-contract.md) : aucune attestation Steam ne sera obligatoire et son absence ne force plus un essai privé. Publisher conserve les contrôles Git/LFS et les empreintes de provenance. Les journaux restent redimensionnables entre les commandes et la navigation.

La [version et le paquet précédent](docs/package-planning.md) sont désormais proposés automatiquement : nom du tag Forgejo, itération `-test.x` en essai privé et historique compatible, avec choix explicite si plusieurs chaînes existent.

Un [essai privé expérimental](docs/private-experiment.md) permet désormais de préparer un paquet à partir de deux références Forgejo lorsque l'identité Steam de la baseline reste non vérifiée. Les commits et contenus effectifs sont contrôlés, aucun justificatif n'est fabriqué et la publication reste bloquée.

Application native C# / Windows Forms, moteur .NET 8 indépendant, sans dépendance NuGet applicative. Le choix utilise les SDK/runtime disponibles sur le poste, OpenSSH et Git existants ; aucune interface hébergée ni extraction de `.pak` n'est nécessaire. Le parcours local utilise des instantanés privés dédupliqués. Les archives modifiées sont transférées entières.

**État : réalisation locale et parcours guidé, aucune distribution publique autorisée.** Le mainteneur a validé le contrat livré, transmis au Coordinateur Neo. Les tests ne prouvent ni raccordement du Launcher 0.1.8, ni recette du jeu, ni accès Web, ni qualification de la référence Steam. Les métadonnées de la copie ReadOnly déclarent le build Steam `26399053` ; cette détection reste distincte de sa qualification.

## Compiler et lancer

Depuis le dossier `Build Publisher` du dépôt Tools, avec le SDK .NET 8 (le `global.json` fixe la famille de SDK), Git et le runtime Windows Desktop .NET 8 :

```powershell
dotnet build Publisher.Windows/Publisher.Windows.csproj -c Release
& ./Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe
```

L'exécutable est dépendant du runtime Windows Desktop, pas autonome. Pour produire un dossier de livraison local :

```powershell
./publish.ps1
```

Le script prépare aussi `publisher-tools.json`, avec les chemins locaux de Git et d'OpenSSH détectés sur le poste. Conserver ce fichier avec l'exécutable et ses DLL : l'Explorateur n'hérite pas nécessairement du PATH du terminal ou de Codex. Publisher lance désormais les exécutables par leurs chemins absolus, avec repli sur le PATH et les emplacements d'installation habituels. Il complète uniquement l'environnement du processus Git pour ses outils auxiliaires, sans modifier le PATH utilisateur/système. Les entrées relatives du PATH ne servent pas à chercher Git dans le dossier du jeu. En cas d'outil ou de clone absent, le message distingue les deux situations.

Cette configuration décrit le poste de préparation et ne contient ni clé ni contenu du jeu. Elle n'est pas destinée au launcher des joueurs ou au serveur Web. Si les outils changent d'emplacement et qu'aucune installation habituelle n'est disponible, préparer de nouveau le dossier Publisher avec ce script. Pour livrer dans un nouveau dossier en préservant une instance ouverte : `./publish.ps1 -OutputDirectory .publisher/app-git-fix`.

Vérification reproductible (aucun service ni jeu lancé, aucune connexion réseau des tests) :

```powershell
dotnet run --project Publisher.Tests/Publisher.Tests.csproj -c Release
& ./Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe --smoke-test
git diff --check
```

Chaque exécution des tests crée un dossier privé unique `.publisher/tests-{id}`. Ne pas passer un dossier déjà utilisé : les versions de fixtures sont elles aussi immuables. Le programme affiche chaque contrôle et sort en erreur à la première régression. Les sorties `bin`, `obj`, `.publisher` restent ignorées par Git.

`verify.ps1` teste aussi le formulaire avec la session synthétique `ui-session.json` : progression, retour, liaison du rapport, sauvegarde/reprise, préparation puis invalidation des actions de publication après modification. L'option `--smoke-test --session <fichier>` ferme ensuite l'application et renvoie un code d'échec si le parcours échoue ; elle ne publie rien. Cette exécution injecte des reçus de sources synthétiques ; les commandes Git d'actualisation et le parseur Steam sont testés séparément sur des fixtures locales. Les résultats initiaux sont dans le [compte rendu de validation](docs/publisher-validation.md) ; l'évolution guidée est décrite dans le [parcours guidé](docs/publisher-guided-workflow.md).

Dans l'environnement Codex Windows restreint, le SDK peut tenter d'écrire son état de télémétrie/cache hors du workspace. Le script [verify.ps1](verify.ps1) place cet état sous `.publisher` et désactive l'initialisation de télémétrie/certificat ; il ne modifie aucune configuration partagée. Il désactive seulement l'audit NuGet de restauration pour cette vérification sans packages applicatifs. La restauration normale garde ses options habituelles.

## Affichage et lisibilité

**Paramètres → Affichage et lisibilité…** permet de choisir 100, 125, 150, 175, 200 ou 250 % avec aperçu. Le réglage agrandit le texte et les contrôles de Publisher, y compris les fenêtres Forgejo et les réglages. Il s'ajoute à la mise à l'échelle Windows : 100 % conserve donc la taille habituelle de l'application sur le poste. Commencer par 150 % ou 200 % si la lecture est difficile sur un écran 4K.

Cliquer **Enregistrer pour la prochaine ouverture**, puis fermer et rouvrir Publisher normalement ; la préparation continue à être sauvegardée par son mécanisme habituel. Le changement ne relance aucun calcul ni opération de publication. **Rétablir 100 %** sélectionne la taille standard ; l'enregistrer pour la prochaine ouverture. Les fenêtres restent redimensionnables et disposent d'un défilement lorsque la taille choisie dépasse l'espace de l'écran. Les boîtes de dialogue système, notamment les sélecteurs de fichiers, suivent les réglages Windows.

Le choix reste dans `interface-settings.json` du profil local de préparation, hors dépôt Git et paquets. Une valeur invalide ou un fichier JSON interrompu revient à 100 %. `verify.ps1` vérifie la persistance et le retour sûr à la valeur standard, puis exécute le parcours graphique complet aux six tailles proposées avec captures privées et contrôle de non-superposition des sélecteurs ; cela ne remplace pas un essai sur les écrans physiques du mainteneur. Le mode DPI Windows Forms est PerMonitorV2.

## Séparation des rôles

Publisher transforme une publication Forgejo figée et une baseline qualifiée en paquet joueur. Le téléchargement Steam, la création de baselines et la maintenance Git relèvent désormais de Git Builder. Leurs sources et tests antérieurs sont conservés dans [legacy-git-builder](legacy-git-builder/README.md), hors compilation Publisher, et dans le tag de sauvegarde publisher/pre-split-2026-12-01.

Le dépôt peut fournir directement la [qualification versionnée de la baseline](docs/repository-qualification.md) : **aucun export Git Builder n'est obligatoire**. Le [contrat d'entrée privé externe](docs/publisher-input-contract.md), accompagné d'un [schéma JSON](docs/publisher-input.schema.json), reste une option pour un justificatif préparé séparément. Aucun dossier Steam local n'est requis. La [sélection des sources](docs/source-modes.md) propose désormais Forgejo ou un dossier local pour chacun des deux rôles, avec quatre combinaisons possibles. Un import JSON ne remplace pas les fichiers d’un dossier local.

## Préparer un paquet

### Connexion aux publications du jeu

La connexion Forgejo est une fenêtre accessible depuis **Paramètres → Connexions → Forgejo…** et ouverte automatiquement si nécessaire. Elle contient Adresse, Identifiant, Mot de passe et le choix visible Utiliser un jeton. Publisher réutilise un accès disponible ; la fenêtre apparaît lorsque les informations manquent ou lorsque le serveur refuse l’authentification. Une indisponibilité réseau laisse la sélection ouverte, avec son message et la possibilité de réessayer via Actualiser. Chargement et journaux décrivent les opérations en arrière-plan.

Après les origines, **Sélection des sources** présente d’abord le dépôt du jeu : liste des dépôts accessibles, propriétaire fourni par la sélection, bouton **Valider** et **Mémoriser ce dépôt par défaut**. Les baselines et publications restent grisées jusqu’à validation de l’identité du dépôt et chargement complet des références. Un dépôt par défaut mémorisé est retrouvé puis validé automatiquement après connexion ; les tags et publications restent des choix explicites. Le propriétaire fait partie du nom complet affiché dans la liste.

L’accès et le dépôt par défaut ont deux options de mémorisation distinctes. Elles sont enregistrées lors de la validation du dépôt. Les secrets restent exclusivement dans le Gestionnaire d’informations d’identification Windows, jamais dans les JSON, paquets ou journaux. Sans mémorisation de l’accès, il reste disponible pendant la session. Sans dépôt par défaut, l’utilisateur doit choisir et valider le dépôt à chaque préparation. Les anciens paramètres sont compatibles ; une autorisation n’est jamais transmise automatiquement à une autre adresse serveur.

Le dépôt et les paramètres sont modifiables pendant la sélection. Après le gel des sources, revenez à **Sélection des sources** pour les changer : les contrôles suivants sont invalidés sans supprimer les anciens paquets. Un changement effectif de dépôt efface ses anciennes sélections ; une actualisation du même dépôt peut retrouver les choix sauvegardés, sans réutiliser leur validation.


Cette connexion lit les publications et leurs notes ; l'accès Git SSH et Git LFS reste nécessaire pour récupérer leurs fichiers. Une erreur d'accès, de certificat ou de pagination bloque l'actualisation ; les redirections HTTP ne sont pas suivies. Les adresses de l'installation et les autorisations sont des réglages privés locaux, absents de cette documentation. Le [compte rendu de cette évolution](docs/publisher-forgejo-workflow.md) distingue tests synthétiques et recette réelle.

**Origine des sources → Sélection des sources → Contenu du patch → Version et notes → Vérifier et préparer → Publication et recette**

La première étape contient uniquement deux groupes de boutons Forgejo / Dossier local. Le parcours local/local ignore la connexion ; les sources mixtes partagent une seule connexion Forgejo. La sélection des tags, publications, dossiers et qualifications intervient ensuite. Le [guide des sources](docs/source-modes.md) décrit les étapes et la capture privée.

Publisher considère la baseline valide en amont et contrôle ses contenus, ses empreintes et la provenance sélectionnée. Les paquets contenant une source locale restent préparables pour revue ; leur publication est bloquée jusqu’à adoption et tests du format par Launcher/Web.

Le fil permet de revenir aux étapes déjà validées. Consulter conserve les résultats ; modifier un choix rend les résultats dépendants à revérifier et désélectionne tout ancien paquet des actions de publication. « Préparation → Consulter un paquet déjà créé… » ouvre explicitement un paquet vérifié dans une vue distincte, sans le faire passer pour le résultat du brouillon courant.

Les choix et l'étape sont sauvegardés automatiquement après une courte pause et à la fermeture. Au démarrage, « Reprendre ma préparation » restaure la publication, les notes et le candidat exact, puis exige de revérifier les sources. Une ancienne préparation reste lisible et conserve ses notes/classements ; elle demande une association explicite à une publication du jeu et à un tag original baseline/. Une perte réseau laisse le travail consultable sans autoriser une préparation non vérifiée. Une nouvelle préparation archive la sauvegarde antérieure ; les paquets ne sont pas effacés. Une seule instance possède un dossier de préparation. Le stockage privé par défaut est `%LOCALAPPDATA%\StarSeagullsPublisher\preparation` ; l'option `--data-directory <dossier privé>` permet un profil distinct. Ce dossier contient les notes, règles, paramètres de connexion sans jeton et reçus privés de provenance (`source-receipt-{version}.json`), jamais des clés de publication. L'autorisation Forgejo reste dans le stockage Windows. Le manifeste public et le contrat de distribution ne sont pas modifiés par cette provenance privée.

Le manifeste représente le **patch complet par rapport à Steam**, et non le delta de la dernière publication. L'historique cumulatif décrit les anciennes empreintes gérées, même après plusieurs versions. Les retraits exigent une propriété locale prouvée, une empreinte connue, et pour un remplacement une sauvegarde originale compatible. Les originaux ne sont pas redistribués. Une suppression d'original dans le candidat est bloquée en V1. Une transition d'un ancien fichier géré vers `preserve` exige une migration et bloque également.

Le rapport et les sessions peuvent contenir des chemins privés : conserver ces fichiers hors des espaces publics. L'export de rapport est explicite. Le paquet public utilise une liste fermée ; rapports, sessions, sauvegardes automatiques, approbations, attestations d'adoption, recettes et journaux ne sont jamais transférés. Les métadonnées `steamapps` sont désormais exclues automatiquement du patch.

## Sélection du contenu et décisions groupées

Le patch est unique : il contient les modifications du client et de son serveur local. Le tableau propose **Inclure**, **Exclure**, **À examiner**, sans édition Solo/Multijoueur à composer. Les anciens usages inclus deviennent `shared` dans les nouvelles préparations graphiques ; les anciens paquets restent lisibles. Un éventuel export serveur seul reste une évolution distincte, non réalisée ici.

Filtrez par fragment de chemin (par exemple `cloud/` ou `.pak`) et par décision. Cochez les fichiers à gauche, puis utilisez **Inclure**, **Exclure** ou **Remettre à examiner** dans la barre d'actions. La case d'en-tête coche/décoche uniquement les fichiers modifiables affichés ; son état intermédiaire indique une sélection partielle. Cocher ne modifie pas la décision et n'invalide pas le rapport. Les actions sont grisées sans fichiers cochés. Changer les filtres décoche les lignes qui deviennent masquées ; une action terminée décoche les fichiers traités. Le compteur montre les fichiers cochés, les résultats et les fichiers restant à examiner dans **tout** le tableau. Le menu de chaque cellule Décision permet aussi de choisir Inclus, À examiner ou Exclu pour un fichier précis. Ce choix renseigne le motif « Choix manuel ».

Les exclusions automatiques de secrets, comptes, sauvegardes et administration sont protégées, grisées, sans case de sélection ni menu de décision, y compris face aux actions groupées et aux imports. Des sources non revérifiées déclenchent un avertissement global et bloquent la sélection ; le type de changement n'affiche plus « À vérifier ». Un retrait d'original reste bloqué par le moteur en V1. Le motif reste modifiable. La section Détails avancés du contenu et son import/export manuel sont supprimés ; la mémorisation automatique des décisions reste active.

Les motifs indiquent leur origine sans répéter la décision : « Choix manuel », « Décision antérieure » pour une décision mémorisée sur les mêmes empreintes, ou `Restauré ("<motif initial>")` lors de la reprise effective du brouillon. Le motif initial reste conservé sans empilement de reprises ; un ancien motif générique ne constitue pas une preuve de choix manuel.

À la reprise d'un brouillon enregistré entre Contenu et Vérification, Publisher revient à la sélection des sources. Les notes et décisions sont conservées ; le dépôt Forgejo et les fichiers doivent être revérifiés pour rétablir la sélection. Un écran ancien déjà ouvert propose aussi **Revérifier les sources…** plutôt qu'un blocage sans issue. Les cases absentes sont réservées aux fichiers protégés ; un contenu non vérifié conserve une case désactivée. La case globale est l'unique commande pour tout cocher. Les actions de fichiers suivent le compteur, immédiatement au-dessus du tableau ; les filtres les précèdent. Placement fondé sur les recommandations [Microsoft Command bar](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/command-bar) et [Carbon Data table](https://www.carbondesignsystem.com/building-blocks/core/components/data-table/guidelines), sans prétendre à une certification de conformité.

Les décisions sont sauvegardées avec les empreintes **baseline et candidat**, y compris l'absence de fichier pour un ajout/retrait, dans le profil privé `content-decisions.json`. Elles sont réutilisées lors d'une nouvelle préparation pour des contenus identiques. Toute modification d'un côté, tout nouveau fichier et tout ancien classement sans empreintes imposent une nouvelle décision. Le moteur vérifie aussi les empreintes des règles liées avant préparation. Les sessions/règles techniques historiques restent compatibles ; leurs règles sans empreintes ne sont jamais approuvées automatiquement par ce tableau.

## Réactivité et journal en direct

La barre d'activité reste fixe en bas : indicateur, libellé tronqué si nécessaire, pourcentage de phase, chronomètre et bouton du journal occupent des colonnes indépendantes. Les boutons **Précédent** et **Suivant** restent visibles en bas à droite avec ces libellés constants ; la préparation du paquet utilise un bouton dédié sur la page Vérification. **Afficher le journal** ouvre un panneau inférieur redimensionnable, repliable, dont la hauteur en lignes est mémorisée dans le profil (`journal-settings.json`). Sa hauteur est ajustée à des lignes complètes (quatre par défaut), avec défilement interne et séparateur déplaçable. Les événements horodatés de la session sont conservés en mémoire (200 lignes maximum). Les notifications par fichier sont échantillonnées toutes les 250 ms pour éviter de saturer le fil graphique. Le journal d'interface reste en mémoire ; il n'enregistre ni identifiants, mots de passe, jetons, commandes brutes ni sorties d'authentification. Il peut afficher des chemins de fichiers privés. Les journaux de publication privés restent distincts.

Les vérifications Git/LFS et calculs de fichiers s'exécutent en arrière-plan. Une validation de sources lit au plus une fois chacun des deux inventaires complets, réutilisant celui de la baseline pour sa qualification. Les contrôles ultérieurs d'analyse/préparation restent requis. La comparaison affiche une progression cumulée sur le nombre de fichiers des deux sources. La vérification atteint 99 %, puis la comparaison des empreintes termine à 100 %, sans remise à zéro entre baseline et candidat. Ce pourcentage ne représente ni les octets ni toute la préparation. Les phases réseau et les captures locales sans total connu gardent un indicateur animé ; aucun temps restant n'est estimé. La connexion Forgejo affiche également un indicateur dans sa fenêtre de réglages. Les contrôles de consentement expérimental et de qualification précèdent toute récupération LFS et tout inventaire volumineux ; les lectures de métadonnées nécessaires pour retrouver la qualification restent permises. Les parcours locaux/mixtes vérifient également leur justificatif avant capture.

Le tableau donne 70 % de la place disponible au chemin et 30 % au motif, après la case et la décision dimensionnées à leur contenu. L'agrandissement de lecture conserve ces proportions au lieu de les recalculer à partir des largeurs temporaires.

## Publication et promotion

Voir [le contrat proposé](docs/publisher-contract-draft.md) et [la passation](docs/publisher-handoff.md). Les boutons deviennent disponibles après préparation/ouverture d'un paquet Forgejo vérifié, mais aucun transfert ne commence sans documents de prérequis et confirmation du paquet précis. **Aucun document d'adoption ou d'approbation de production n'est fourni avec ce dépôt.** Les justificatifs de fixtures ne sont pas des autorisations réelles.

Le fichier privé `PublicationSettings` désigne `contractFile`, `adoptionFile`, `approvalFile`, `signingKeyFile`, `sshKeyFile`, `acceptanceFile` (ou null) et `betaReceiptFile` (ou null). Les deux clés doivent être hors de tout dépôt et hors du paquet. Les clés ne sont jamais sérialisées ni transférées. Aucune clé opérationnelle n'a été lue pour développer ou tester l'application.

`Adoption` exige le hash exact du contrat adopté, les preuves Launcher/Web/confiance, la référence authentifiée de compatibilité serveur, l'identité/clé publique de signature et le responsable. `PublicationApproval` lie SHA-256 du manifeste, canal, révision et responsable ; la boîte de confirmation montre cette cible exacte. La signature proposée est ECDSA P-256/SHA-256 P1363 sur les octets UTF-8 exacts, revue/adoption et tests croisés indispensables avant usage réel.

L'adaptateur de production cible uniquement le Web documenté, par OpenSSH avec `BatchMode=yes` et `StrictHostKeyChecking=yes`, puis lecture HTTPS sans redirection. L'hôte doit être préalablement connu et authentifié par l'administrateur. L'application ne peut ni accepter une nouvelle clé hôte ni contourner un certificat. Elle transfère par SSH/stdin (protocole SSH, pas bibliothèque SFTP), crée les URL versionnées sans remplacement, vérifie chaque fichier en HTTPS, puis remplace `latest.json` sous verrou `flock` avec contrôle du hash précédent. Linux distant requis : `sh`, `sha256sum`, `cut`, `ln -T`, `mv -T`, `flock`. Ces prérequis et permissions restent à vérifier avec Web Dev.

Une promotion ne transfère aucun contenu versionné : elle revérifie les URL beta, exige le reçu de publication beta et une recette liée au même manifeste/index, puis signe les métadonnées stable. La recette comprend Launcher utilisé, multijoueur, Solo, installation initiale, saut de versions et restauration. Le moteur interdit les builds décroissants et révisions rejouées. La gestion des retours volontaires de canal reste à adopter avec Launcher ; elle n'est pas contournée par le Publisher.

Les journaux privés conservent l'intention validée, les preuves et le dernier checkpoint avant annonce. En cas d'incertitude après renommage, **relire l'index et comparer le hash attendu** au journal ; ne pas forcer un retour arrière. Conserver paquet, signature locale et reçus pour une reprise : une signature ECDSA régénérée n'a pas forcément les mêmes octets. Une correction de contenu exige une nouvelle beta. L'application n'a aucune action de déploiement du serveur DEV, d'installation du jeu ou de gestion des comptes.

La fenêtre principale conserve sa structure fixe lors de l'agrandissement de lecture : seuls les tableaux et les pages dont le contenu dépasse réellement la place disponible défilent. Ouvrir le journal redimensionne la zone de travail, sans déplacer la navigation ou les commandes de suivi. Cocher/décocher tout conserve la ligne de tête, la cellule active et le défilement horizontal du tableau.

La barre de progression est masquée hors opération, sans déplacer les autres commandes. Son remplissage dessiné représente exactement la valeur de phase affichée ; seule une phase sans total connu utilise une animation, arrêtée à la fin de l'opération. Les cases du tableau et de son en-tête sont des carrés dessinés selon le DPI Windows et la taille de lecture choisie ; les lignes et l'en-tête réservent la hauteur correspondante, en conservant les interactions souris/clavier et l'accessibilité de la case globale.

L'aide complémentaire du parcours est accessible par les repères « ? » immédiatement après le titre ou le libellé associé. Survol, focus clavier ou clic ouvrent une infobulle ; aucune fenêtre modale d'aide n'est créée. Les erreurs, conflits et indications nécessaires pour poursuivre restent affichés. Les confirmations génériques d'opération et de sauvegarde réussie ne sont plus répétées ; les erreurs de sauvegarde restent visibles. La progression et son pourcentage sont regroupés sur une ligne, avec le fichier en cours sur la ligne inférieure. La colonne de sélection est non redimensionnable et sa largeur suit la hauteur de l'en-tête ; les glyphes sont ramenés à 16 unités de base, adaptées au DPI et à la taille de lecture.

Les cellules de sélection ne passent plus par l'édition native du tableau : chaque clic gauche dans la première colonne bascule exactement une fois le fichier modifiable, et Espace conserve cette action au clavier. Les fichiers protégés restent exclus. Les tests simulent les messages souris Windows avant et après changement de focus ; le texte du motif est synchronisé avant tout rafraîchissement pour préserver la sauvegarde automatique.

Le bloc **Dépôt cible** regroupe sur une seule ligne **Changer de cible**, la liste du dépôt, **Mémoriser** et **Valider**, avec un alignement vertical commun. Après validation, le choix reste verrouillé ; seul Changer de cible permet de le modifier. Actualiser conserve la cible et ne rafraîchit que ses versions.

L’état Forgejo reste affiché dans la barre des menus : connecté en vert, déconnecté en rouge. Le bloc Détails des références est retiré ; le nombre de baselines figure à gauche de Baseline et son aide à droite. Les erreurs bloquantes restent affichées et journalisées.

**Changer de cible** déverrouille le choix et relit les dépôts ; Valider charge automatiquement les versions de la nouvelle cible. **Actualiser** conserve la cible verrouillée et relit seulement ses publications et références Git, en parallèle, sans requête de liste des dépôts ni nouvelle lecture de leur identité. Un échec conserve la cible mais bloque les versions et permet de réessayer.
La cible Forgejo est celle choisie par le mainteneur, sans nom de dépôt imposé. Sa validation contrôle la cohérence entre le choix, la réponse API et l’adresse Git annoncée. Si le cache configuré correspond à cette cible, il est réutilisé ; sinon Publisher crée un cache bare privé distinct sous le profil de préparation (`repository-caches/`), sans modifier le remote ou les fichiers du clone initial. Une route SSH connue du même serveur est conservée pour respecter les redirections de ports ; les chemins des dépôts restent ceux de la cible. Aucun checkout du jeu actif n’est effectué.

Les baselines (`baseline/`) et publications restent requises pour continuer : leur absence vide les sélecteurs au lieu de déclarer le dépôt incorrect. Les commits et contenus LFS sont vérifiés contre l’origine de la cible choisie. Le format de préparation normal conserve cette origine dans le manifeste ; le profil de publication Web/Launcher Star Seagulls reste réservé à son dépôt. Les anciens formats de qualification/import et d’essai privé restent propres à ce profil ; cette évolution ne déclare pas une prise en charge universelle des contrats de distribution.

Le titre de la référence originale suit la présentation des publications : « Original de référence — 1 baseline trouvée », ou le pluriel correspondant, sans aide redondante.
Les blocs de préparation partagent les mêmes titres sur bordure, marges et espacements intérieurs. La référence originale et la version à distribuer ont la même largeur et le même décalage entre le titre et leur sélecteur. La zone de travail est centrée horizontalement et limitée à une largeur de lecture adaptée au zoom/DPI, y compris pour les étapes Contenu, Version, Rapport et Paquet. La navigation et le journal restent hors de cette zone. Les aides redondantes de Sélection des sources et Original de référence, ainsi que le message technique Choix modifiés, sont retirés de l’affichage.

La confirmation Notes du paquet protège le texte déjà présent lorsqu’une autre publication est choisie : remplacer, conserver ou annuler la sélection. Elle ne s’affiche pas pour des notes identiques à celles de la publication choisie, même avec des retours de ligne Windows/Forgejo différents. Des notes réellement différentes restent protégées ; le message ne présume plus qu’elles ont nécessairement été saisies manuellement.

## Corrections issues de l’audit IHM du 3 décembre 2026

Les détails de **Version et notes** défilent lorsque l’espace manque, avec navigation et journal conservés hors de la page. Le suivi du focus révèle le contrôle et, lorsque la place le permet, sa ligne de libellé. Le bandeau des étapes utilise des intitulés courts lorsque les intitulés complets ne tiennent plus ; le titre de page conserve le nom complet de l’étape.

La consultation d’un paquet conservé présente uniquement **Retour à la préparation**, sans progression ni validation du brouillon. Son statut et ses restrictions précèdent le chemin et l’empreinte. La reprise d’un brouillon indique version, étape, source et date de sauvegarde disponibles, sans requête réseau. Une information absente est signalée comme non renseignée.

Le rapport propose **Fichier — Action — Taille — Motif**, avec des actions en français, des unités explicites et une répartition de largeur adaptative ([documentation Microsoft sur les colonnes Fill](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/controls/column-fill-mode-in-the-windows-forms-datagridview-control)). **Détails du fichier…**, également accessible par double-clic, conserve taille exacte, chemin et empreinte complète ; les deux derniers peuvent être copiés. Les états à vérifier, en cours, réussi et bloqué sont distincts. Toute modification invalide le résultat et interdit sa préparation. Les formats du rapport exporté et des manifestes sont inchangés.

La vue de travail **À examiner et inclus** évite de placer les exclusions protégées avant les fichiers utiles ; le filtre complet et les compteurs permettent de les consulter. Le rapport possède aussi une option **Afficher les exclusions**. Cocher ne modifie toujours pas une décision, et les actions groupées restent limitées aux fichiers modifiables affichés. Les compteurs s’accordent au singulier et au pluriel.

Une source non sélectionnée affiche l’action attendue près de son sélecteur. Une tentative de progression incomplète est journalisée comme telle. Consulter les réglages de lisibilité/cache, choisir des notes, exporter le rapport ou choisir un paquet conservé ne démarre pas de chronomètre de traitement ; la vérification effective du paquet choisi possède son activité propre. Les erreurs d’enregistrement des réglages restent gérées.

Les régressions graphiques sur fixtures privées couvrent les six tailles proposées, réduction puis agrandissement/restauration de fenêtre, détails ouverts avec journal, largeur et états du rapport, filtres, compteurs, absence de fausse activité et consultation d’un paquet avec brouillon incomplet. Les captures sont privées sous `.publisher/`. Les fenêtres masquées ne permettent pas d’attester le focus natif : le chemin de révélation utilisé par le suivi du focus est testé directement. Le parcours au clavier dans la fenêtre visible, le lecteur d’écran, les contrastes mesurés et les différents DPI Windows physiques restent à recetter. Aucun accès réseau réel, publication, transfert, changement de contrat ou lancement du jeu n’est nécessaire à cette recette.

## Suite du contre-audit IHM

Le retour depuis un paquet conservé restaure maintenant une vue complète du paquet préparé pour le brouillon : manifeste en mémoire, dossier, empreinte, résumé, statut privé/normal et conditions d’activation des actions. Cette restauration ne relance pas de contrôle Steam, Git ou d’historique. Elle ne remplace pas la vérification effective du paquet lors d’une publication. Si le brouillon a changé ou n’a aucun paquet correspondant, l’écran affiche **Aucun paquet associé à cette préparation**, avec les actions désactivées. Les régressions couvrent A normal/B privé, A privé/B normal, passage par le rapport puis retour à Publication et absence de paquet correspondant.

Un résultat de filtre vide affiche **Aucun fichier ne correspond aux filtres** et un bouton **Effacer les filtres**. Un contenu non chargé ou sans différence possède un message distinct. Les notifications d’actions utilisent également le singulier. Une reprise récente sans publication explique le choix manquant ; la mention d’ancien format est réservée aux formats historiques. Dans les réglages de lisibilité, les commandes et le retour d’enregistrement sont conservés dans un pied de fenêtre indépendant de l’aperçu défilant, y compris quand celui-ci est agrandi à 250 %.

Le suivi de focus ajouté par Publisher ne déplace plus un contrôle déjà entièrement visible et évite de programmer un déplacement pendant un clic de souris. Le défilement natif WinForms reste intact. Le déplacement signalé dans l’ancienne version était une suspicion, pas une cause formellement reproduite. Sur la version corrigée, une recette native isolée à 125 % a confirmé l’ouverture du dialogue **Déclarer un premier paquet…** par un clic unique sur le bouton visible, sans déplacement de celui-ci. La recette native a été arrêtée après détection d’une interaction sur le poste ; le cas après défilement, le focus natif complet, l’écriture de l’export, le contenu du presse-papiers, les lecteurs d’écran, les contrastes et la matrice des DPI physiques ne sont pas attestés par ce contrôle.

La recette native utilise uniquement des fixtures synthétiques dans un profil distinct. Pour l’initialisation QA, `--smoke-test --interaction-review --session <fixture> --ui-scale 125` prépare directement la page Version et laisse cette instance ouverte. Un apphost privé nommé `Publisher.InteractionReview.exe` peut lire la demande adjacente `interaction-review.json` (`session`, `readingScale`) lorsque le pilote Windows ne permet pas de passer des arguments. Le nom normal `Publisher.Windows.exe` ignore ce fichier. Ces sorties et demandes de recette restent sous `.publisher/`, hors Git et hors publication.
