# Préparer depuis Forgejo sans export Git Builder

Le dépôt Forgejo est la source principale de Publisher. Git Builder peut aider à préparer, qualifier et versionner le jeu ; son utilisation n'est pas obligatoire. Un dépôt qualifié permet de choisir une publication et une baseline puis de préparer le patch sans importer de fichier externe et sans disposer d'une installation Steam locale.

## Qualification versionnée

Publisher recherche un document `SteamQualification` à ce chemin dans le commit de la publication choisie :

```text
.publisher/steam-qualifications/<commit-baseline>.json
```

Le format est celui du champ `steam` du [contrat des références externes](publisher-input-contract.md) : commit original, SHA-256 de son inventaire effectif, AppID, build, manifestes des dépôts, preuve d'acquisition contrôlée, responsable et date. Le fichier est un blob JSON normal ; il n'inclut ni fichier de jeu, ni clé, ni chemin local obligatoire. Les métadonnées .publisher restent exclues du patch joueur.

Pour qualifier une publication existante sans déplacer son tag ni refaire ses contenus, Publisher accepte aussi ce même chemin dans une branche dédiée **publisher-metadata**, actualisée dans refs/remotes/origin/publisher-metadata. Il fige le commit du catalogue récupéré et retrouve le justificatif par SHA de baseline. Cette branche peut être préparée avec Git Builder ou une autre procédure de maintenance contrôlée ; Publisher ne la crée ni ne l'envoie lui-même.

La preuve doit être enregistrée hors du commit original qu'elle qualifie : inclure dans la baseline elle-même un document qui contient l'empreinte de tout son inventaire créerait une dépendance circulaire. Le commit de publication ou le catalogue séparé convient. L'original et les anciens tags restent immuables.

Une qualification en conflit entre publication et catalogue bloque la préparation. Un tag existant, un inventaire de fichiers ou un appmanifest Steam ne devient pas automatiquement une qualification indépendante de l'acquisition. Si aucune preuve n'est disponible, le message précise ce manque au lieu d'imposer Git Builder ou de fabriquer une attestation.

Publisher vérifie la publication par l'API, les tags/commits par Git, puis le contenu effectif Git/LFS et l'inventaire de baseline. Le justificatif et son origine (commit de métadonnées et chemin) sont conservés dans le profil/journal privé. Avant analyse/préparation, une nouvelle actualisation détecte une qualification déplacée ou modifiée et exige une nouvelle revue.

## Connexion et disponibilité des commandes

Le bouton **Se connecter à Forgejo** figure dans le menu principal sous forme de bouton natif. Sans accès mémorisé, il ouvre les paramètres d'adresse/identifiant/mot de passe ; après une connexion réussie, il charge les publications et les références Git. Avec un accès mémorisé, il tente directement la connexion et l'actualisation. Une erreur de réseau ou d'authentification n'autorise aucun travail implicite hors ligne.

La publication et la baseline sont grisées avant chargement réussi de l'API et des références Git, ainsi que lorsque leur liste est vide. La baseline n'est activée qu'après choix d'une publication. Une perte d'actualisation grise à nouveau les choix et la continuation depuis les sources, en conservant le brouillon. Une connexion API seule ne prouve pas l'accès Git SSH ni la présence des contenus LFS.

## Justificatifs externes et éventuel mode local

Les options avancées permettent d'importer un justificatif qualifié ou une référence externe compatible. Ce mode de preuve est indiqué dans le brouillon et ne doit pas être confondu avec la provenance des fichiers : ceux-ci sont toujours lus dans les commits Git sélectionnés et vérifiés. **Importer un JSON ne fournit pas un jeu ou un paquet source local complet.**

La [sélection indépendante des sources](source-modes.md) ajoute maintenant le choix Dossier local pour chaque rôle, avec qualification et instantanés propres. Lorsque les deux sources sont locales, les choix Forgejo et la connexion sont désactivés. Un import JSON de justificatif ne remplace toujours pas les contenus nécessaires. Les paquets locaux/mixtes sont préparables pour revue ; leur publication exige l'adoption de leur provenance par Launcher/Web.

## Livraison et limites

Les tests utilisent des dépôts et qualifications synthétiques. Ils couvrent une qualification directement dans une publication, un catalogue indépendant pour une ancienne publication, l'absence de preuve, les conflits et métadonnées modifiées, et un parcours graphique allant jusqu'au paquet sans import externe. La connexion rapide est testée avec des routes simulées sans appel réel ; les comportements API/Git restent couverts séparément sur fixtures.

Cette livraison ne qualifie pas l'ancienne baseline réelle, ne modifie aucun tag du jeu et n'ajoute pas de métadonnées dans son dépôt. Elle ne prouve pas l'accès Web, la recette du launcher ou une publication beta/stable réelle.
