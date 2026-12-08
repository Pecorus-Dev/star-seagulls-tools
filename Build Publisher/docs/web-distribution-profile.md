# Profil de distribution Web de Publisher

Le parcours normal utilise **Paramètres → Distribution Web**. Il ne demande plus
le chemin d’un JSON à l’étape Paquet conservé. Le profil est mémorisé sur le poste,
indépendamment des accès Forgejo ; son nom et sa destination sont rappelés avant
le contrôle de publication.

## Destination et fichiers privés

La destination du transport et du contrat actuels est affichée en lecture seule :
- SSH : coredockerusr@10.0.0.20, port 22 ;
- dossier : /srv/starseagulls/public/updates/client/ ;
- origine : https://starseagulls.nawakseagulls.fr/updates/client/.

Le profil n’est pas un moyen de changer implicitement le contrat, la route du
launcher ou le serveur. Les paramètres de cible sont verrouillés tant que le
transport demeure spécifique à cette destination. Le nom du profil et les
références des fichiers privés sont modifiables : clé SSH, clé de signature,
contrat, adoption, approbation du manifeste/canal, recette et reçu bêta pour stable.
Les deux derniers ne sont pas requis pour publier une bêta.

Seuls les chemins sont enregistrés dans website-profile.json, dans le profil
privé local de Publisher. Les clés ne sont pas copiées ni intégrées aux paquets.
Les gardes existantes imposent de les conserver hors Git et hors des sorties.
La configuration JSON précédente peut être importée dans le dialogue ; le chemin
mémorisé par une ancienne version est aussi repris au premier chargement. Les
entrées JSON explicites restent compatibles avec les usages techniques existants.

## Contrôler la connexion

Cette commande mémorise les champs, puis contrôle la connexion SSH et HTTPS :
- authentification avec la clé indiquée ; vérification d’hôte stricte conservée ;
- présence et lecture du dossier distant ;
- lecture HTTPS des index bêta et stable sans suivre les redirections ; un index
  absent (404) est accepté pour une destination encore vide.

Le contrôle ne crée aucun fichier, verrou, version ni annonce. Il ne teste pas
l’écriture et ne valide pas la signature ou le contenu d’un index existant. Son
résultat l’indique explicitement. Il est annulable et borné à 45 secondes ; une
nouvelle session ne présume pas que l’ancien contrôle garantit la connectivité.
Les erreurs de ce contrôle n’invalident pas la connexion Forgejo indépendante.
OpenSSH utilise IdentitiesOnly=yes et UpdateHostKeys=no ; le contrôle n’ajoute
pas de confiance d’hôte automatiquement et ne désactive pas sa vérification.

## Publication

Au contrôle du paquet, Publisher génère sa configuration technique privée à
partir du profil. Les contrôles existants restent obligatoires : contrat exact,
adoption, clé correspondant à la racine de confiance, approbation du manifeste,
canal et révision précis, puis recette/reçu bêta pour stable. Les paramètres et
leurs dépendances sont figés par empreinte pour la confirmation ; toute modification
impose un nouveau contrôle. Mémoriser le profil n’est pas une approbation permanente.

Le protocole de transfert, les objets immuables, le contrôle HTTPS et l’annonce
atomique en dernier restent ceux de [Publication Web](web-publication.md).
Aucune distribution réelle n’a été exécutée pour développer ce formulaire.

## Vérification

Tests synthétiques : profil par défaut, clé manquante avant connexion, enregistrement
sans copie des clés, redémarrage, résultat de contrôle ne valant pas autorisation
de publication, annulation et configuration générée utilisée par le moteur existant.
Le formulaire et ses erreurs ont été consultés à 100 % et 200 %, sans défilement
horizontal ; le défilement vertical du dialogue conserve l’accès à tous les champs.
Ce contrôle visuel ne constitue pas une certification d’accessibilité ou de DPI.
