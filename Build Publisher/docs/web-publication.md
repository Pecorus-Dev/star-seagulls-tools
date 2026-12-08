# Publication depuis l’interface Web locale

## Forgejo Patch

L’écran final propose **Contrôler la publication Forgejo**. L’accès d’écriture
est indépendant de l’accès aux sources : jeton `write:repository` limité au
dépôt Patch, sans identifiant utilisateur, Git ni SSH pour cette opération.
Le mode mot de passe reste disponible dans le panneau d’accès.

Le canal bêta/stable est proposé à partir du nom de version, puis choisi
explicitement. La confirmation rappelle version, canal, destination et SHA-256
du manifeste. Annuler cette confirmation n’effectue aucune écriture distante.
Une confirmation expire après dix minutes et ne peut servir qu’une fois.

L’envoi crée sur la branche par défaut du dépôt cible un commit contenant :

- `releases/{version}/manifest.json` ;
- `releases/{version}/release-notes.fr.md` ;
- `releases/{version}/artifact.json`, avec empreintes du manifeste et du ZIP.

Il crée ensuite `v{version}` sur ce commit et une publication brouillon. Son
archive `patch-{version}.zip` contient uniquement la liste publique du manifeste :
payload, manifeste et notes. Rapports privés, reçus, clés, brouillons et fichiers
non référencés ne sont jamais archivés. Chaque entrée du ZIP est contrôlée
contre le manifeste avant envoi. L’archive distante est relue et hachée avant
de rendre la publication visible. La progression couvre archivage, transfert
et vérification ; les octets transmis/reçus font avancer le pourcentage.

Une interruption peut laisser commit, tag ou publication brouillon. Réessayer
contrôle les contenus existants, réutilise les objets identiques et refuse
les conflits. Aucun tag, commit ou fichier déjà publié n’est remplacé ou
supprimé. Une publication visible sans archive conforme nécessite une
réconciliation ; un reçu local seul n’est pas une preuve de l’état distant actuel.

Les API utilisées sont celles du Swagger Forgejo du serveur : modification
multi-fichiers, tags, releases et pièces jointes. Les redirections sont refusées ;
le jeton ne peut suivre une adresse d’archive fournie par l’API vers un autre hôte.
Un refus 403 reste distinct d’un jeton invalide, d’une panne réseau et d’un délai.
La durée totale d’une tentative Forgejo est limitée à trente minutes.

## Historique automatique

Avec deux sources Forgejo et un dépôt Patch configuré, la vérification récupère
l’historique complet des publications visibles. Les manifestes sont lus dans
les métadonnées au commit exact du tag, puis leur identité est contrôlée avec
`artifact.json` et la publication relue. Aucun payload n’est téléchargé pour
cette recherche. Le dernier build compatible devient le prédécesseur.

Un historique vide complet détermine le premier paquet automatiquement.
Une lecture refusée/incomplète, des métadonnées absentes, un build ambigu ou
une migration de baseline ne deviennent jamais une déclaration de premier paquet.
Une version déjà publiée est bloquée. Sans dépôt Patch, le parcours local
conserve le choix d’un manifeste précédent vérifié ou la déclaration explicite
du premier paquet. L’historique des anciennes publications sans ces métadonnées
nécessite une migration préparée ; il n’est pas reconstruit par supposition.

## Distribution au launcher

Publier dans Forgejo ne modifie pas le launcher. **Contrôler la distribution**
raccorde le moteur signé existant, ses protections et ses reçus. Le serveur cible
reste celui du contrat :

- stockage : `coredockerusr@10.0.0.20:/srv/starseagulls/public/updates/client/` ;
- lecture publique : `https://starseagulls.nawakseagulls.fr/updates/client/`.

Ce transfert utilise un accès SSH dédié au stockage Web, distinct de Forgejo.
OpenSSH et une clé d’hôte déjà connue sont requis. Il conserve les écritures
immuables et la comparaison atomique de l’index ; il ne s’agit pas d’une copie
SFTP de ZIP. Le launcher reçoit toujours ses fichiers/manifeste aux routes
adoptées, sans changement du format de distribution.

Le fichier privé de configuration est compatible avec les réglages de l’ancien
programme. Exemple structurel, à remplir avec les validations réelles :

```json
{
  "contractFile": "C:/PublisherPrivate/contract.md",
  "adoptionFile": "C:/PublisherPrivate/adoption.json",
  "approvalFile": "C:/PublisherPrivate/approval-beta.json",
  "signingKeyFile": "C:/PublisherPrivate/signing.pem",
  "sshKeyFile": "C:/PublisherPrivate/website-key",
  "acceptanceFile": null,
  "betaReceiptFile": null
}
```

Les formes exactes d’`Adoption`, `PublicationApproval`, `Acceptance` et
`PublicationReceipt` restent définies dans [le contrat](publisher-contract-draft.md)
et `Publisher.Core/Models.cs`. L’approbation vise le manifeste exact, le canal,
la révision et son approbateur. Les preuves d’adoption Launcher/Web/confiance et
la clé de signature correspondante restent obligatoires. Les clés doivent rester
hors Git et hors des paquets. Ni l’interface ni ses tests ne fabriquent une adoption
de production. Les paramètres et fichiers associés sont revérifiés après confirmation.

La bêta transfère les seuls fichiers publics, vérifie leurs empreintes HTTPS,
ajoute la signature puis annonce atomiquement le canal signé. La promotion stable
exige la recette du paquet bêta effectivement distribué et vérifie à nouveau les
objets distants ; elle ne réenvoie pas les payloads. Le profil actuel accepte
l’origine historique SSH du jeu et son équivalent HTTP exact, sans élargir
automatiquement les profils de distribution à tous les dépôts Forgejo.

Les essais privés restent non publiables. Les formats locaux/mixtes ne sont pas
promus en formats de distribution par ce raccordement. Les reçus privés liés au
SHA-256 du manifeste distinguent la publication Forgejo de l’annonce Web.
Un envoi partiellement confirmé impose de réconcilier l’index ou la release ;
aucun retour arrière distant automatique n’est effectué.

## Vérification de développement

La suite Web couvre l’API Forgejo simulée, le ZIP, les interruptions/reprises,
les conflits immuables, le refus d’hôtes étrangers, les confirmations et la
lecture d’historique. Elle exécute aussi les commandes Web de distribution bêta
et de promotion stable avec un stockage local isolé et une clé synthétique.
La suite Core conserve les contrôles de signature, rejouement, historique,
recette et restauration. Une recette visuelle privée vérifie le récapitulatif
et l’annulation de la confirmation.

Aucune de ces preuves ne constitue une publication réelle, une adoption du
protocole par le launcher, ni une validation des permissions d’écriture du
jeton du mainteneur. Aucun paquet du jeu n’est envoyé durant ces tests.
