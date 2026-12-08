# Interface Web locale — première migration

Le comportement de [session et de reprise](workspace-continuity.md) a été
complété : accès mémorisés vérifiés au lancement, enregistrement des champs
pendant la saisie et reprise directe après contrôle des sources figées.

## Fonctionnement

`Publisher.Web.exe` est un programme Windows local. Il démarre un serveur HTTP
sur `127.0.0.1`, avec un port libre choisi par Windows, puis ouvre le navigateur.
Une icône reste dans la zone de notification : **Ouvrir Publisher** et
**Quitter Publisher**. Fermer un onglet ne ferme pas le programme. Plusieurs
onglets voient la même préparation ; une seule opération peut être exécutée à
la fois. Une seconde instance ne peut pas écrire dans le même profil.

**Quitter Publisher**, depuis la page ou l'icône, arrête le serveur, retire
l'icône et termine la boucle Windows. Une opération en cours bloque cette
fermeture : attendre sa fin puis réessayer. Aucun démarrage automatique ni
service Windows n'est installé.

Le navigateur reçoit une clé de session aléatoire dans le fragment initial de
l'adresse, immédiatement retiré de l'adresse affichée et conservé dans
`sessionStorage`. Elle est renouvelée à chaque lancement. Les API exigent
cette clé ; les requêtes provenant d'une autre origine ou d'un autre hôte sont
refusées. Il n'y a pas d'écoute LAN, de CORS, de cookies d'authentification,
de CDN ni de télémétrie de l'interface. Les ressources HTML/CSS/JS sont
embarquées dans l'assembly. Le programme utilise le navigateur par défaut.

## Compilation et lancement

Depuis le dossier `Build Publisher`, avec le SDK .NET 8 sélectionné par
`global.json` :

```powershell
./publish-web.ps1 -OutputDirectory '.publisher/web-local-v1'
& '.publisher/web-local-v1/Publisher.Web.exe'
```

La sortie dépendante du framework nécessite les runtimes **.NET Desktop 8** et
**ASP.NET Core 8**. Pour une sortie Windows x64 comprenant ses runtimes :

```powershell
./publish-web.ps1 -OutputDirectory '.publisher/web-local-self-contained' -SelfContained
```

La variante autonome n'est pas attestée tant qu'elle n'a pas été compilée et
testée séparément. Pour compiler, Git, Git LFS et SSH doivent être disponibles.
Le script copie la distribution Git complète (outils auxiliaires, LFS et notices
de licence compris) dans `tools/git` du paquet privé. `publisher-tools.json`
référence ce Git relativement à son propre dossier : une mise à jour de Codex
ou un déplacement du paquet ne périme plus un chemin de runtime versionné.
Conserver le dossier de livraison complet, pas seulement l'exécutable.
Le parcours Web n'exige plus OpenSSH : API, Git et LFS utilisent l'adresse Web
et le compte ou jeton configurés. Le script ne change pas le PATH partagé.
Aucun serveur Web public n'est requis.

L'authentification HTTP du compte Forgejo est distincte du chargement Git
des références. Le prérequis Git est contrôlé avant la création du cache ;
une erreur d'outil local ne doit pas être interprétée comme un refus du mot de passe.

Profil par défaut : `%LOCALAPPDATA%/StarSeagullsPublisher/web`. Un profil isolé
peut être choisi avec `--data-directory <chemin absolu>`. Il doit rester privé,
hors Git et hors des installations du jeu pour les captures locales.

## Parcours et conservation

Les origines Forgejo/local peuvent être choisies séparément pour l'original
et la version modifiée depuis **Paramètres → Sources**, puis mémorisées pour
les nouvelles publications. Le parcours commence directement à **Sélection
des sources** et comporte cinq étapes ; le choix des origines n'est plus une
étape répétée. **Modifier les sources…** sur cette page permet une exception
pour la préparation courante, sans changer les réglages par défaut sauf si la
case correspondante est cochée. Un changement effectif invalide les calculs
et revient à la sélection ; appliquer des origines identiques préserve l'état.
Chaque brouillon reprend ses propres origines, indépendamment des préférences
actuelles. À la mise à jour, les origines du dernier brouillon Web actif sont
reprises comme valeurs par défaut si aucun réglage dédié n'existe encore.

Une connexion mémorisée est réutilisée dès l'ouverture d'une préparation
Forgejo. Le dialogue s'ouvre si des informations manquent ou si l'accès est
refusé ; les erreurs de réseau restent indiquées dans le parcours.
Le dépôt doit être validé avant de sélectionner ses baselines et publications.
Les références sont récupérées dans un **cache Git Web propre au profil**
(`repository-caches-web`) ; aucun checkout ou pull du jeu actif n'est exécuté.
L'URL Git est construite depuis le serveur et le dépôt validés par l'API.
L'adresse SSH annoncée et les anciennes routes locales ne sont plus utilisées.
Les anciens caches SSH restent intacts. Les nouveaux manifestes enregistrent
l'origine Web sans identifiant ; un ancien historique portant une origine SSH
reste refusé si son identité diffère, sans réécriture silencieuse du manifeste.

L'identification Git/LFS est transmise par un en-tête Basic limité à l'URL du
dépôt, avec le mot de passe ou le jeton comme secret. En mode jeton, aucun
identifiant de compte n'est demandé : le transport Git/LFS emploie le nom
fixe `token`, sans lien avec le propriétaire du dépôt. Publisher n'interroge
pas le profil `/user`. **`read:repository` suffit à la préparation**, avec un
jeton limité au dépôt source. Ne pas ajouter `read:user` : cette portée est
incompatible avec les jetons limités à des dépôts précis. Pour la future
publication dans le dépôt Patch, un jeton distinct limité à ce dépôt avec
`write:repository` conviendra aux commits/tags/publications/pièces jointes.
Le registre de paquets (`write:package`) nécessiterait un autre modèle de droits ;
ce raccordement n'est pas implémenté ici.
Le panneau **Accès Forgejo** sépare **Lecture des sources** et **Écriture des
patchs**, avec les chemins des dépôts rappelés. Les deux proposent un jeton
par défaut à l'ouverture du panneau ; choisir **Identifiant et mot de passe** expose ces champs et les
droits de compte, sans réutiliser silencieusement le secret de l'autre mode.
La recette du 7 décembre 2026 couvre les deux formulaires : jeton sélectionné
à l'ouverture, identifiant masqué et désactivé, champs de compte révélés
uniquement en choisissant le mot de passe. Les tests Web vérifient l'API sans
identifiant et le téléchargement Git/LFS avec un jeton synthétique sur un
serveur local. La validation Git/LFS sur le Forgejo réel avec un jeton du
mainteneur reste à effectuer ; un succès avec le mot de passe ne la remplace pas.
L'accès source est verrouillé après la sélection des sources ; revenir en
arrière pour le modifier. Le réglage de destination reste accessible.
Les deux cases portent le libellé **Mémoriser l'accès**. Le bandeau global
compte les accès vérifiés pendant cette session : 0/2 en rouge, 1/2 en orange
avec le rôle validé, 2/2 en vert. La mémorisation seule ne vaut pas validation.
Une nouvelle vérification du dépôt Patch retire son ancien état validé
jusqu'au succès ; un échec ne conserve pas un faux statut vert. La validation
du dépôt Patch reste une lecture de métadonnées, sans preuve du droit d'écriture.

L'accès de publication dispose de son propre espace Windows
`StarSeagullsPublisher/ForgejoPublication/…`, distinct de celui de lecture même
si les deux rôles visent le même dépôt. Les seuls réglages de destination
persistés dans `forgejo-publication-access.json` sont le serveur/dépôt, le nom
de compte et le mode ; aucun secret n'y figure. **Vérifier l'accès** consulte
uniquement les métadonnées du dépôt. Cette lecture ne prouve pas le droit
d'écriture effectif du jeton : aucun commit/tag/publication de test n'est créé.
Le statut le rappelle. L'envoi effectif est une action distincte dans l'écran final,
décrite dans [Publication Web](web-publication.md).

En mode mot de passe, le nom du compte peut être mémorisé comme paramètre non secret, séparément du
jeton conservé dans Windows. Les secrets restent dans l'environnement des processus enfants,
jamais dans leurs arguments, l'URL ou les fichiers Git. Les assistants de
credentials et les traces sont désactivés pour ces commandes, ainsi que les
redirections HTTP et les protocoles non Web. Le point d'accès LFS est fixé au
dépôt choisi. La vérification TLS reste active. L'adresse locale actuellement
en HTTP reste HTTP ; cette évolution n'installe pas de terminaison HTTPS.

Les listes de dépôts sont vides tant que la lecture API authentifiée n'a pas
réussi. Une nouvelle tentative de connexion efface les anciennes listes ; un
échec ne laisse pas les dépôts du compte précédent sélectionnables. Une erreur
Git après une connexion HTTP réussie est présentée comme une erreur de
chargement des références et ne redemande pas le mot de passe du compte.

Les erreurs sont classées : réseau injoignable/interrompu, délai dépassé,
certificat TLS, identification refusée (401), droits insuffisants (403), erreur
du serveur (5xx). Un 404 reste « introuvable ou masqué par les droits », sans
prétendre savoir si le dépôt a été supprimé ou si le jeton l'exclut. Les erreurs
Git/LFS sont distinguées lorsque le diagnostic fournit un statut ou une cause
reconnaissable ; sinon la cause est annoncée comme indéterminée. Les traces
brutes contenant potentiellement un secret ne sont pas exposées. Une perte
de connexion aux sources retire le statut connecté et désactive les listes
périmées. Un échec du seul accès de publication ne déconnecte pas les sources.

Les tags et commits sont figés, leur cohérence API/Git contrôlée, et les
contenus LFS vérifiés par le moteur existant. Les sources locales font l'objet
d'une capture explicitement autorisée dans un magasin privé. Les différences
sans décision restent à examiner. Les actions groupées ne concernent que les
fichiers modifiables correspondant aux filtres ; les exclusions protégées
restent non modifiables. Le paquet complet inclut les modifications du serveur
localhost, sans créer une édition Solo indépendante.

Les préparations sont désormais des **brouillons nommés**, conservés séparément
dans `drafts/<identité>.json` dans le profil privé. Le menu **Brouillons** permet
de créer, reprendre, renommer, archiver et restaurer chaque préparation. Créer
un brouillon ne remplace plus les autres. Le précédent brouillon Web est copié
dans ce catalogue au premier démarrage, sans effacer sa sauvegarde d'origine.
`draft.json` demeure une copie de travail du brouillon actif pour la continuité
avec les versions antérieures. Les champs
visibles sont enregistrés après une courte pause de saisie et avant un retour
ou la commande Quitter. Fermer l'onglet tente un dernier enregistrement ; en cas
d'arrêt brutal ou d'erreur, l'heure de sauvegarde confirmée reste la référence.
La fermeture via l'icône conserve le dernier état reçu par le programme, sans
pouvoir lire une saisie non envoyée dans un onglet. Le brouillon Windows antérieur n'est ni remplacé ni importé
automatiquement dans ce premier format Web ; il reste utilisable avec l'ancien
exécutable.

L'action d'accueil est **Nouvelle publication** : elle ouvre une préparation
qui reste enregistrée comme brouillon tant qu'elle n'est pas publiée.
**Enregistrer**, en bas à gauche, complète la sauvegarde automatique sans quitter
la page. **Mes brouillons**, dans l'en-tête, ramène à la liste après enregistrement.
Les choix d'origines peuvent ainsi être sauvés sans valider l'étape suivante.
La commande d'archives n'est affichée que lorsqu'au moins un brouillon est
archivé. Son compteur et son état développé sont explicites ; afficher/masquer
agit uniquement sur le groupe des archives, jamais sur les brouillons actifs.

À la reprise, les notes et décisions sont restaurées, avec leurs motifs
d'origine. L'application contrôle automatiquement les sources figées puis
revient directement à l'étape enregistrée. Un rapport antérieur est reconstruit
après ces contrôles ; il n'est pas réutilisé sans vérification. Les anciens
brouillons dépourvus d'état de reprise demandent une première revérification manuelle.
Le paquet conservé peut être consulté séparément ; le retour restaure tout le
contexte du paquet associé au brouillon, sans substituer le paquet consulté.
Si le brouillon possède déjà un export local et que sources, décisions, notes,
version et empreintes correspondent encore, cet export est rétabli après
contrôle, sans nouvelle fabrication ni faux conflit de version. **Modifier le
brouillon associé** reprend au contraire les réglages après revérification des
sources. Un export absent ou altéré n'est jamais réutilisé silencieusement.

L'avertissement de version occupée propose **Archiver l'export et refaire cette
version**. Les exports reconnus sont déplacés dans `.publisher-archives` sous
le dossier de sortie choisi ; **Paquets locaux** permet leur restauration tant
que la destination est libre. L'archivage ne supprime pas les fichiers et ne
modifie pas de publication distante. Les dossiers sans manifeste Publisher,
les sources, caches et installations du jeu sont refusés. Aucun écrasement
n'est autorisé lors d'une restauration.

**Publications Forgejo du Patch** consulte séparément les publications et leurs
notes avec l'accès au dépôt Patch configuré. Cette consultation est en lecture
seule, ne crée pas de brouillon à partir d'une publication et ne modifie aucun
tag ou fichier distant. L'accès manquant est demandé uniquement à l'ouverture
de cette consultation. L'envoi effectif vers Forgejo est disponible dans l'écran final.

Le réglage de lecture de 90 à 200 % est conservé dans le profil. Le journal
redimensionnable se trouve entre les commandes d'activité et Précédent/Suivant.
Le pourcentage combine les deux inventaires lorsqu'un total fiable est connu ;
les phases sans total restent identifiées par leur libellé et leurs journaux.
Les phases sans total fiable n'affichent
plus de barre animée : leur libellé, leur durée et leurs journaux restent
visibles. La vérification du paquet compte les fichiers de la baseline et du
patch ensemble. La préparation suit les recontrôles des sources, les exports,
le contrôle final et la finalisation ; le pourcentage mesure ces unités de
travail, pas une estimation du temps restant.

À l'étape Version et notes, la disponibilité est vérifiée à la saisie de la
version ou du dossier de sortie. Une version déjà présente dans ce dossier
est signalée immédiatement, puis refusée avant de quitter cette étape et
avant de relancer une analyse. Le contrôle final d'immuabilité est conservé.
Le contrôle de disponibilité ne crée aucun dossier ni paquet ; il ne remplace
pas le futur contrôle des versions publiées dans Forgejo.
La lecture Forgejo est revérifiée à l'ouverture d'une préparation qui en a besoin ; l'accès au
dépôt Patch n'est pas exigé pour comparer les sources ou fabriquer un paquet
local. Les fonctions de publication sont séparées de cette préparation et exigent
un contrôle puis une confirmation explicite.
Lorsqu'un accès Patch est déjà mémorisé ou disponible dans la session, il est
également revérifié en lecture sans afficher de demande de secret. Son absence
ou son échec laisse la préparation des sources disponible ; il devra être
renseigné au moment d'une publication effective.

La récupération LFS annonce ses phases et lit les compteurs du client Git LFS
(fichier courant et octets de ce fichier). Le pourcentage de vérification
couvre ensuite l'ensemble baseline + patch, sans prétendre mesurer un total
de téléchargement inconnu. Le premier passage peut récupérer beaucoup de
contenus ; le cache privé est réutilisé ensuite. Le journal rappelle une
attente toutes les 15 secondes ; il ne s'agit pas d'une preuve de progression.
Les connexions et transferts sans activité ont des délais de réseau et chaque
commande Git réseau est limitée à 30 minutes.

**Annuler le traitement** interrompt les lectures réseau et la vérification des
sources, tue uniquement les processus Git enfants concernés et invalide une
vérification incomplète. Les contenus déjà téléchargés restent en cache. Cette
commande ne propose pas d'interrompre une fabrication de paquet en cours.
Elle est aussi accessible dans le dialogue de connexion pendant une attente.

**Paquets locaux** liste les résultats figés de l'action Préparer le paquet,
indépendamment du brouillon qui conserve les choix modifiables. La présence
d'un paquet dans ce catalogue ne constitue pas un reçu de publication. Les
anciens paquets sont conservés sans déplacement ni suppression automatique.

## Limites de cette tranche

Cette migration réutilise `Publisher.Core` et ses formats sans modifier les
contrats Launcher/Web. Le [raccordement de publication](web-publication.md)
expose maintenant Forgejo (commit, tag, ZIP, release), l'historique distant,
la distribution signée et la promotion stable. Les contrats réellement adoptés,
clés et validations restent nécessaires pour l'annonce Web. Les variantes
serveur ne sont pas générées. Sans historique Forgejo configuré, le parcours
local conserve le manifeste précédent ou la déclaration explicite du premier paquet.

L'ancien exécutable Windows est conservé pendant la migration. Ce document
ne présente pas la nouvelle interface comme un remplacement fonctionnel de
toutes ses actions avancées de distribution.

## Tests

```powershell
dotnet run --project Publisher.Web.Tests/Publisher.Web.Tests.csproj -c Release
dotnet run --project Publisher.Tests/Publisher.Tests.csproj -c Release
```

Les essais Web utilisent des sources synthétiques dans un dossier temporaire
privé : API locale, restrictions d'accès, exclusions, décisions, paquet complet,
historique, version immuable, reprise, séparation des paquets consultés, arrêt
du listener et cycle réel STA/NotifyIcon. L'ouverture du navigateur est injectée
dans ce dernier test pour ne pas manipuler le navigateur de l'utilisateur.

Pour une recette visuelle sans jeu ni connexion distante :

```powershell
& 'Publisher.Web.Tests/bin/Release/net8.0-windows/Publisher.Web.Tests.exe' `
  --preview-file '.publisher/web-preview.json'
```

Ce mode écrit l'adresse locale et les chemins des fixtures dans le fichier
privé indiqué. Il reste actif jusqu'à Quitter depuis la page. Il utilise le même
serveur et les mêmes ressources que l'application, mais n'installe pas d'icône.
Ne pas partager cette adresse de session ni utiliser ce mode pour publier.

La recette locale ne prouve pas une publication réelle, une intégration
Launcher, une qualification Steam, une mesure de contraste, un test lecteur
d'écran, ni une matrice de DPI physiques.
