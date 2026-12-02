# Préparer un essai privé

**Décision en vigueur, 3 décembre 2026 :** Publisher considère la baseline sélectionnée valide en amont. Le document SteamQualification reste utilisable par les anciens outils, mais son absence ne bloque plus une nouvelle préparation et ne force pas un essai privé. Le [contrat des références sélectionnées](publisher-reference-contract.md) remplace ici les anciennes mentions de qualification obligatoire. Les essais privés existants ne sont pas convertis ; préparer un nouveau paquet normal.

Le mode expérimental permet d'examiner un vrai paquet quand la référence Steam n'est pas encore vérifiée. Le premier parcours concerne deux sources Forgejo : une baseline et une publication figées. Il ne nécessite ni acquisition complète du jeu ni application Git Builder.

## Parcours

1. Choisir les sources et se connecter à Forgejo.
2. Sélectionner la baseline et la publication, puis choisir **Préparer un essai privé…** et confirmer.
3. Vérifier les sources et classer les différences. Les fichiers inconnus restent à examiner ; les fichiers administratifs et personnels restent exclus.
4. Choisir une version privée et ses notes, vérifier le rapport puis préparer le paquet.

La mention **Référence Steam non vérifiée** reste affichée. Les contenus Git/LFS, les empreintes, les conflits de chemins et le classement restent contrôlés. Les modifications non committées du client actif ne sont pas incluses. Une préparation reprise exige une nouvelle confirmation de l'essai pour les sources sélectionnées.

La génération d'un paquet n'est pas une installation ou une recette du jeu. Multijoueur et Solo sont des catégories de fichiers ; leur fonctionnement devra être essayé séparément.

## Format et blocage de publication

Le manifeste utilise **star-seagulls.publisher-experiment/1**. Le champ steam est null ; experiment contient le statut unverified, les identités Git et inventaires SHA-256 des deux sources ainsi que la raison de l'essai. Aucun BuildID, date de qualification ou responsable de qualification n'est fabriqué.

Le paquet contient les fichiers modifiés admis, les notes et le manifeste. Le rapport privé conserve les exclusions et les décisions. Il ne contient pas automatiquement tous les fichiers du jeu ou les originaux inchangés. Les archives modifiées sont copiées comme fichiers complets.

Les boutons beta/stable restent désactivés. Le moteur de publication refuse également le paquet avant tout appel au transport, y compris après réouverture. Le paquet n'a aucun ensemble de fichiers publics autorisé. Supprimer son statut ou changer son schéma ne fournit pas la qualification requise par les formats ordinaires.

Une vérification Steam ultérieure exige une nouvelle préparation. Le paquet expérimental existant n'est pas promu par simple changement de libellé.

## Référence Steam choisie et version disponible

Publisher travaille sur la baseline sélectionnée, qui reste immuable. La découverte d'un build Steam plus récent doit donner une information à qualifier, sans remplacer le tag choisi ou bloquer automatiquement une préparation destinée à l'ancienne version. Git Builder ou un outil connexe peut préparer cette nouvelle référence séparément ; Publisher demeure indépendant pour lire les sources et préparer le paquet.

SteamDB aide à identifier le build et les manifestes historiques. Une concordance d'identifiants ne prouve pas l'égalité des fichiers. Les empreintes complètes et la couverture de tous les dépôts nécessaires doivent être contrôlées avant qualification. Une information sur le client modifié ou la date d'un tag constitue seulement un indice.

Le premier essai utilise le repli expérimental quand ces preuves ne sont pas accessibles. Le contrôle automatique d'une nouvelle version Steam dépend d'une observation récente disponible ; cette livraison ne prétend pas disposer d'un service de veille Steam. Consulter SteamDB ne déclenche aucun changement de baseline.

## Reproduction privée pour maintenance

L'exécutable fournit aussi le point d'entrée de maintenance `--prepare-private-test <requête privée JSON>`. Le document contient request (BuildRequest), reason obligatoire et, facultativement, originalDirectory. Cette commande appelle le même moteur expérimental que l'interface et ne lance pas le jeu.

Les règles sont des chemins exacts, avec usage et motif. Une qualification n'est pas inventée si le champ qualificationFile est vide. Le dossier de sortie doit rester privé et distinct des sources, installations et dépôts de code. Aucun fichier réel du jeu ne doit entrer dans GitHub ou dans les fixtures synthétiques du dépôt Tools.

Si originalDirectory est fourni, une comparaison supplémentaire lit les fichiers admis de cet original et les compare à la baseline. Le reçu distingue same-admitted-files et differences-found. Une égalité entre ces deux copies locales ne constitue pas à elle seule une qualification Steam.

Le script de maintenance `Write-PrivateExperimentReport.ps1 -PackageDirectory <dossier privé du paquet> -OutputPath <nouveau rapport privé.html>` produit un rapport lisible sans modifier le paquet. Il recalcule les empreintes des contenus et du manifeste, échappe les textes HTML et refuse d'écrire le rapport dans un dépôt Git ou sur un rapport existant. Les chemins et données réels restent dans l'espace privé choisi.

## Vérifications

Les tests synthétiques couvrent le consentement, la reprise, l'absence de preuve fictive, les exclusions, le contrôle d'intégrité et le refus de publication sans transport. Les parcours Windows incluent la préparation et la réouverture d'un essai aux tailles proposées. Les tests qualifiés existants continuent de s'appliquer.
