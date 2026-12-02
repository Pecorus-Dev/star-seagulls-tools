# Répartition des responsabilités : références et patchs

Orientation demandée par le mainteneur le 3 décembre 2026. Le regroupement de Git Builder et de la gestion des baselines reste à organiser avec le Coordinateur ; aucun nouvel outil ni raccordement Launcher n'est déclaré réalisé par cette livraison.

## En amont de Publisher

Le module de gestion des baselines (Baseline Manager/Publisher, éventuellement dans Git Builder) acquiert ou identifie l'original Steam, exploite les manifestes exacts, vérifie les contenus et fait approuver une référence immuable. Il conserve ses preuves et enregistre la qualification dans le dépôt privé. Un numéro de build identique ne suffit pas à lui seul à établir l'intégrité.

Git Builder prépare les modifications client et serveur localhost, leur adaptation à une nouvelle baseline et les versions internes. Il ne doit pas écraser le travail de modding lors d'une nouvelle acquisition Steam. Le regroupement en une application reste possible, avec deux fonctions distinctes.

## Build Publisher

Le parcours courant choisit une baseline et une publication Forgejo. Avec Suivant, Publisher retrouve automatiquement l'approbation enregistrée, contrôle qu'elle désigne le commit retenu et que les contenus Git/LFS utilisés correspondent à son inventaire. Ces lectures servent au calcul et à l'intégrité du patch ; elles ne refont aucune acquisition, connexion Steam ou qualification Steam.

Le format existant est conservé : `SteamQualification`, recherché dans la publication ou sur `origin/publisher-metadata`, à `.publisher/steam-qualifications/<commit-baseline>.json`. Il lie commit, inventaire, AppID, build, manifestes, preuves, responsable et date. Cette livraison ne crée aucune attestation pour la référence réelle non encore qualifiée. Le seul nom d'un tag `baseline/` ne constitue pas une approbation.

Une approbation absente bloque le parcours publiable avant récupération LFS. L'essai privé demeure explicite, non publiable et distinct ; une alternative apparaît dans l'écran après constat d'absence. Il est également accessible par **Préparation → Sources avancées**.

Les champs techniques d'identité et de qualification ne sont plus à remplir dans l'écran courant. Les anciennes préparations et les références externes déjà approuvées restent lisibles. **Sources avancées** permet un import compatible, le retour à l'approbation Forgejo et la revue d'un tag déplacé. L'import d'une attestation seule et l'export d'inventaire pour qualification ne sont plus proposés comme actions de préparation usuelles.

Pour une source locale, le dossier et son approbation préalable restent nécessaires ; sa capture produit un instantané privé. Le dossier des instantanés se règle dans **Paramètres → Stockage des sources locales**, avant verrouillage des sources. Le format local/mixte demeure à adopter avec Launcher/Web avant distribution.

## Launcher et Web

Le Launcher contrôle l'installation effective du joueur, les builds supportés, les empreintes, les conflits, sauvegardes, restaurations et interruptions. Publisher prépare le patch complet et les métadonnées ; il ne remplace pas ces contrôles. Une nouvelle version Steam n'autorise ni remplacement automatique de la baseline choisie ni modification automatique des builds supportés.

La lecture du numéro de build disponible et l'alerte de nouvelle version sont des observations distinctes de la qualification initiale. Aucun service automatique de veille Steam n'est ajouté ici. Les contrats signés, tests de distribution et approbations beta/stable restent nécessaires.

## Journaux de l'interface

Les commandes d'activité et de visibilité précèdent le panneau redimensionnable des journaux. **Précédent / Suivant** restent sous ce panneau, en bas à droite. La hauteur du panneau est mémorisée ; le texte reste composé de lignes entières. Les tests graphiques contrôlent cet ordre avant et après redimensionnement à toutes les tailles de lecture proposées.
