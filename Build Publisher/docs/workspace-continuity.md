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
ramène à la sélection avec une explication ; le programme ne conserve pas le
contexte d’un autre brouillon. Une modification du manifeste précédent invalide
le rapport, sans jeter les sources et réglages déjà rétablis.

Les brouillons créés avant cette évolution ne disposent pas de ces informations.
Ils gardent tous leurs champs mais nécessitent une première revérification des
sources. Un message l’explique ; les sauvegardes suivantes deviennent directement
reprenables. Les paquets publiés ne sont jamais modifiés par une reprise.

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
