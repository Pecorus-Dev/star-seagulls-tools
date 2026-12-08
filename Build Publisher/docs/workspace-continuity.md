# Interface, session et reprise des brouillons

## Session Forgejo

Au lancement normal de `Publisher.Web.exe`, les deux accès mémorisés dans
Windows sont vérifiés en arrière-plan, séparément : lecture des sources et
accès au dépôt Patch. Cette vérification utilise seulement l’API des dépôts,
sans téléchargement Git/LFS, profil utilisateur ni écriture de test. Chaque
contrôle est borné à vingt secondes et son résultat est visible dans le bandeau
et le journal. Le statut 2/2 signifie accès API vérifiés ; il ne constitue pas
une preuve d’écriture ni une qualification de distribution Web.

La session réutilise ensuite ces accès. Les nouvelles publications ne relancent
pas une connexion identique ni la liste des dépôts pour en prouver à nouveau
l’existence. Le chargement des références d’une cible reste une opération
distincte et visible. Un échec du jeton Patch ne bloque pas la comparaison des
sources ; le parcours local reste utilisable sans attendre une connexion Forgejo.

Un jeton mémorisé n’est pas présumé valable indéfiniment : un refus réel, une
révocation, une perte réseau ou un changement de cible restent pris en charge.
Le formulaire est demandé lorsque l’opération exige un accès absent/refusé.
Pour une reprise, une reconnexion réussie relance automatiquement cette reprise
avec le même brouillon et le même choix de consultation/modification.

## Enregistrement et navigation

**Mes brouillons**, dans l’en-tête, ramène à la liste. **Enregistrer**, en bas à
gauche près de l’état de sauvegarde, enregistre le brouillon courant sans quitter
son écran. **Précédent** et **Suivant** restent à droite.

Les champs de sélection des sources et de version/notes sont enregistrés après
une courte pause de saisie (700 ms), sans reconstruire le formulaire ni perdre
le focus. La navigation et la fermeture explicite vident aussi les modifications
en attente. La fermeture d’un onglet tente un dernier enregistrement avec une
requête `keepalive` ; elle n’arrête pas le programme. Une fermeture brutale du
navigateur/processus ou une erreur disque ne permet pas de garantir cette dernière
requête : l’état confirmé par l’heure de sauvegarde reste la référence.

Les décisions de contenu et les étapes validées sont enregistrées par le moteur.
Les coches de sélection du tableau restent un outil de travail temporaire ; elles
ne constituent pas une décision et ne sont pas un contenu à distribuer.

## Reprise exacte

Chaque brouillon vérifié possède un état privé `{id}.checkpoint.json`, séparé de
sa fiche nommée. Il lie les choix, les identités/inventaires des sources figées,
les références sélectionnées et l’état du rapport ou du paquet préparé. Aucun
secret ne figure dans cet état. Les fichiers sont remplacés atomiquement ; un
état qui ne correspond plus aux choix sauvegardés n’est pas réutilisé.

**Reprendre le brouillon** :

1. Rétablit ses propres choix et sa connexion, distincts des autres brouillons.
2. Vérifie les identités Forgejo sélectionnées par l’API, puis les objets déjà
   présents dans son cache Git/LFS. Une reprise normale ne relance pas le fetch
   ou le téléchargement LFS.
3. Rouvre les instantanés locaux précédemment approuvés et en contrôle les objets.
   Elle ne recapture pas silencieusement le dossier source devenu mutable.
4. Revient directement à l’étape sauvegardée. Un rapport précédemment vérifié est
   recalculé sur les sources figées ; un paquet conservé est vérifié puis réassocié
   à sa propre identité. Aucun résultat n’est déclaré valide par simple lecture
   d’une ancienne interface.

La reprise annonce une progression globale couvrant les deux sources et, si
nécessaire, la reconstruction du rapport. Les traitements de lecture peuvent
être annulés. Les champs et décisions restent conservés lorsqu’un contrôle échoue.
Un tag déplacé, un instantané absent/altéré ou un état de reprise incohérent
interrompt la reprise sur l’étape visée avec une explication et des actions explicites ;
le programme ne conserve pas le contexte d’un autre brouillon. Une modification du manifeste précédent invalide
le rapport, sans jeter les sources et réglages déjà rétablis.

L’accueil distingue les brouillons reprenables, les choix récupérables et les
brouillons vides. **Reprendre le brouillon** n’est proposé que si l’état correspond
aux choix sauvegardés et si ses caches/reçus existent. Le contrôle intégral des
contenus et des identités distantes reste exécuté à la reprise : une disponibilité
constatée à l’accueil ne garantit pas que les fichiers ou droits n’ont pas changé
entre-temps.

Sans état complet mais avec des informations utiles, **Récupérer les choix**
ramène volontairement à la sélection des sources ; cette limite est expliquée
sur la fiche avant le clic, sans alerte tardive d’« ancien brouillon ». Un brouillon
vide conserve Renommer et Archiver, mais sa reprise est désactivée. Aucune donnée
n’est supprimée automatiquement. Les paquets publiés ne sont jamais modifiés par
une reprise.

## Présentation et recette

Les blocs partagent les mêmes espacements, titres et alignements de champs.
Leur largeur s’adapte à la taille de lecture. La structure ne doit pas imposer
de largeur supérieure à la fenêtre ; les tableaux et le contenu trop haut gardent
leur défilement propre. Les cases de sélection suivent aussi l’échelle de lecture.

La recette de développement couvre les étapes Contenu, Version, rapport vide,
rapport vérifié et paquet préparé après recréation de la session ; les choix
restent associés aux instantanés approuvés même si le dossier local change.
Elle teste aussi les jetons simulés au démarrage, les rôles indépendants, une
reprise avec un vrai cache Git/LFS synthétique, un tag déplacé et un état de
reprise invalide. Les essais visuels ont contrôlé l’autosauvegarde sans perte de
focus, le retour au bon écran après arrêt complet et les formats 800×700,
1280×900 et 3840×2160 à des tailles de lecture de 100 et 200 %.
Ces dimensions sont des fenêtres de navigateur ; elles ne constituent pas une
matrice de DPI Windows, ni une certification d’accessibilité.

## Retour Web Dev Neo reçu le 8 décembre 2026

Le rapport Web confirme que la cible documentée du transport Publisher correspond
au stockage existant. Le serveur sert des fichiers statiques et n’extrait pas le
ZIP Forgejo. Les accès et outils observés en lecture seule ne remplacent pas une
recette d’écriture, de concurrence et de reprise. Aucun fichier de patch/index
n’était présent dans `/updates/` au moment de ce relevé. La consommation du
protocole par le launcher et les preuves de confiance restent à démontrer.

Ce chantier d’interface n’a effectué ni transfert ni intervention serveur.
Les validations de publication restent celles de [Publication Web](web-publication.md).

## Retours arrière, journal et confirmation — correction du 8 décembre 2026

La page visitée et la dernière étape validée sont désormais enregistrées séparément.
Fermer après un retour aux sources ou au contenu ne fait pas perdre l’accès au
rapport ni au paquet vérifié. Précédent et le bandeau consultent les étapes sans
invalidation. Suivant sur les mêmes sources conserve les instantanés, sans copie
locale ni téléchargement Git/LFS ; les mêmes décisions et paramètres ne détruisent
pas les résultats. Un paquet propre au brouillon reste consultable même si sa
version est naturellement déjà occupée sur disque ; il n’est jamais réécrit.

Les champs sources et version/notes déjà contrôlés sont protégés en consultation.
Une commande explicite autorise la modification avec une explication de ses effets.
L’ouverture puis l’annulation de cette modification ne change aucun résultat.
Les propositions de sources ne sont pas autosauvegardées avant validation ; une
navigation qui les abandonne demande confirmation. Modifier réellement une décision
après vérification demande aussi confirmation. Les recalculs concernent les étapes
dépendantes ; les exports conservés ne sont jamais supprimés par cette invalidation.

Lister les autres dépôts ne change pas la cible et peut être annulé. Une actualisation
inchangée conserve les sources figées et les calculs. Des références déplacées ou
disparues sont signalées ; leur adoption demande une modification explicite. Une
panne réseau ne jette pas le travail local. Les gardes d’identité/intégrité avant
préparation et publication restent actives.

Pendant l’inspection, le compteur de fichiers ne remplace plus le chemin courant
par un simple nom de phase. Le journal suit les nouvelles lignes tant qu’on ne le
consulte pas. Un défilement vers le haut, une interaction clavier ou une sélection
suspendent le suivi : le texte affiché reste figé pour permettre lecture et copie,
même quand le tampon de session tourne. **Reprendre le suivi** affiche les dernières
lignes reçues et revient en bas. Le tampon demeure borné (500 lignes côté session,
200 transmises à l’interface) ; il ne constitue pas un historique disque illimité.

La confirmation d’envoi sépare Version, Canal, Destination et Manifeste SHA-256.
Les longues valeurs reviennent à la ligne ; la largeur du dialogue reste bornée
par la fenêtre et les actions peuvent passer à la ligne. Aucun format signé ni
contrat de distribution n’est modifié.

Principes consultés : [GOV.UK, Check answers](https://design-system.service.gov.uk/patterns/check-answers/)
et [Microsoft, Confirmations](https://learn.microsoft.com/en-us/windows/win32/uxguide/mess-confirm).
Le guide Microsoft est ancien et utilisé pour ses principes de confirmation,
pas comme certification visuelle actuelle. La consultation conserve les saisies ;
les confirmations annoncent une conséquence importante, sans délai artificiel.

Recette ajoutée : aller-retour sources/contenu/version/rapport/paquet sans changement,
refus d’une modification non confirmée, annulation de modification, nouveau brouillon
isolé, fermeture sur une étape antérieure puis restauration de la progression,
actualisation Forgejo inchangée et absence de fetch Git/LFS sur Suivant inchangé.
Le contrôle visuel synthétique a vérifié la pause/reprise du journal avec ajout
continu de lignes, la conservation du paquet après les retours, et la confirmation
sans défilement horizontal à 650×720 (100 %) et 1100×900 (200 %).
Aucune publication réelle n’a été effectuée pendant cette recette.

## Reprise visible et profil Web — complément du 8 décembre 2026

Dès la demande de reprise complète, l’interface affiche l’étape enregistrée dans
le bandeau, avec un écran « Reprise en cours ». Aucun formulaire ni ancien résultat
n’est présenté comme déjà valide. Les commandes de parcours restent bloquées ;
le journal et l’annulation restent accessibles. Le texte d’état demeure exposé
aux technologies d’assistance, même pendant le contrôle.

Après réussite, le véritable écran restauré devient disponible. Après échec ou
annulation, l’étape visée reste affichée avec **Réessayer**, **Revenir aux sources**
et **Retour aux brouillons**. Le retour aux sources est un choix explicite : aucune
redirection ni sauvegarde de l’état partiellement restauré n’est déclenchée par
l’erreur. Le brouillon enregistré reste intact pour une nouvelle tentative. Un
accès refusé peut être renseigné à nouveau depuis Réessayer, sans changer l’étape
visée. Une simple récupération de choix sans checkpoint reste un parcours distinct.

Le pied de page utilise trois rangées à l’accueil (bandeau des étapes masqué),
quatre dans le parcours ; sa place ne dépend plus d’une rangée de grille vide.
Le formulaire **Paramètres → Distribution Web** et son contrôle sans écriture
sont décrits dans [le profil de distribution Web](web-distribution-profile.md).
