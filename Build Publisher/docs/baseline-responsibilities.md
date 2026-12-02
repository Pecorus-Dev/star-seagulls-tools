# Répartition des responsabilités : références et patchs

Décision du mainteneur, 3 décembre 2026 : Build Publisher considère la baseline choisie comme originale valide en amont. Il ne demande ni document de validation, ni connexion Steam, ni lecture de SteamDB pour préparer le patch. Le [contrat des références sélectionnées](publisher-reference-contract.md) décrit le format résultant.

## En amont de Publisher

Le module de gestion des baselines (Baseline Manager/Publisher, éventuellement dans Git Builder) acquiert ou identifie les originaux Steam, examine les manifestes exacts et leurs différences, puis enregistre les références privées. Une validation Steam et ses preuves peuvent être conservées par cet outil. Leur production ne conditionne pas le calcul du patch dans Publisher.

Git Builder gère les modifications client et serveur localhost, leur adaptation aux nouvelles baselines et les versions internes. Son regroupement avec la gestion des baselines reste à organiser avec le Coordinateur ; aucune fusion ni nouveau programme ne sont déclarés réalisés ici.

## Build Publisher

Le parcours choisit la référence originale et la version modifiée, fige les commits ou les instantanés locaux, vérifie les contenus Git/LFS et calcule les différences. Il conserve les inventaires et la provenance, exige les décisions sur les différences et ne redistribue que les fichiers admis du patch complet. Il ne déduit aucune identité Steam certifiée du seul numéro de build.

Le document SteamQualification et publisher-metadata ne sont plus des prérequis. Les anciens formats et imports volontaires restent lisibles. Un essai privé reste un choix explicite non publiable ; les anciens paquets expérimentaux ne sont pas convertis. Pour quitter un ancien brouillon privé : Préparation → Sources avancées → Préparation normale (sans attestation Steam), puis revérifier les sources et préparer un nouveau paquet.

Les dossiers locaux sont capturés dans un espace privé avec confirmation du contenu à utiliser. Le réglage du stockage se fait avant verrouillage des sources. Les fichiers de travail du jeu ne sont pas modifiés par Publisher.

## Launcher et Web

Le Launcher contrôle l'installation effective du joueur, les builds supportés, les empreintes, conflits, sauvegardes, restaurations et interruptions. Une nouvelle version Steam ne remplace pas automatiquement la baseline choisie et ne devient pas automatiquement un build supporté.

Le nouveau format de provenance doit être adopté et testé avec Launcher/Web avant distribution réelle. L'approbation du paquet précis avant beta et la recette de la beta distribuée avant stable restent requises. Une préparation locale, un commit et un push ne prouvent pas une publication ou une recette du jeu.

## Journaux

Le panneau redimensionnable reste sous les commandes d'activité et au-dessus de Précédent / Suivant, en bas à droite. Sa hauteur est mémorisée et les lignes restent entières aux tailles de lecture proposées.
