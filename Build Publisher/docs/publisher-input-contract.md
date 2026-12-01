# Référence qualifiée Git Builder → Publisher, version 1

Contrat d'entrée privé facultatif, utilisable par Git Builder ou tout autre producteur compatible. Le parcours principal lit la [qualification versionnée dans le dépôt](repository-qualification.md) et n'impose aucun export externe. Son export dans Git Builder reste à réaliser par son responsable ; cette livraison ne prétend pas que Git Builder le produit déjà. Le schéma machine est [publisher-input.schema.json](publisher-input.schema.json).

La référence transporte uniquement des métadonnées : origine privée attendue, tag de publication, commit candidat, tag de baseline et qualification Steam liée à son inventaire. Elle ne contient ni chemin local obligatoire, ni jeu, ni clé ou mot de passe. Les notes viennent de la publication Forgejo et restent modifiables pour le paquet. Les archives modifiées sont traitées entières en V1.

## Champs

| Champ JSON | Exigence |
| --- | --- |
| schema | `star-seagulls.publisher-input/1` |
| forgejoRepository | Origine canonique du dépôt privé du jeu, identique à GitSource.GameOrigin |
| releaseTag | Tag exact de la publication Forgejo à distribuer |
| candidateCommit | SHA Git figé, 40 ou 64 caractères hexadécimaux minuscules |
| baselineTag | Tag exact de l'original, dans baseline/ |
| steam | SteamQualification : commit original, SHA-256 de l'inventaire effectif, AppID 212070, build, manifestes de dépôts, preuve d'acquisition, responsable et date UTC de qualification |

Une qualification ne certifie pas à elle seule la compatibilité fonctionnelle de tous les anciens paquets avec une nouvelle baseline. Le changement de baseline et ses restaurations restent soumis au contrat Launcher/Web et aux essais correspondants ; le moteur bloque actuellement un historique de patch incompatible avec la baseline.

## Parcours et contrôles

1. Configurer une fois le cache Git et la connexion Forgejo dans les paramètres Publisher, puis actualiser les publications.
2. Pour utiliser un justificatif externe, ouvrir les détails avancés puis importer la référence JSON. Publisher conserve une copie privée adressée par empreinte dans son profil local et propose automatiquement la baseline correspondante. Lors des préparations suivantes dans ce mode de preuve externe, une référence unique déjà importée pour ce tag est retrouvée automatiquement. Plusieurs références nécessitent un import explicite pour choisir celle à utiliser. Le bouton Utiliser la qualification du dépôt revient au parcours principal.
3. Vérifier les sources : l'API confirme la publication et son tag ; Git confirme les commits des deux tags ; les contenus LFS sont récupérés puis l'inventaire effectif de la baseline est comparé à la qualification. Aucun original Steam local n'est requis, aucun checkout/pull des fichiers de travail n'est effectué.
4. Les états de vérification ne sont jamais réutilisés aveuglément après réouverture. Toute modification du document importé ou de sa preuve après contrôle bloque la suite. Un tag déplacé ou supprimé, un candidat différent, une qualification incomplète ou un contenu LFS manquant/altéré bloque la préparation.
5. Après classement du contenu, vérification puis préparation, Publisher produit le paquet complet, le manifeste et les notes. La publication beta exige les prérequis communs et l'approbation du paquet précis ; la recette puis la promotion stable réutilisent les mêmes contenus.

Le JSON est un document de provenance privé : son format ne constitue pas une attestation cryptographique de Valve. Il doit provenir d'une acquisition et d'une qualification contrôlées dans Git Builder. Publisher vérifie ses correspondances avec les contenus Git mais ne peut pas prouver l'acquisition Steam à partir d'une simple déclaration arbitraire.

## Migration et limites

Les préparations Publisher existantes restent lisibles. L'ancien champ steamRoot est ignoré ; ses fichiers ne sont ni modifiés ni nécessaires. Les notes, le classement, les commits et les paquets conservés sont préservés. Un ancien justificatif SteamQualification peut être importé explicitement dans les détails avancés puis lié à une baseline choisie dans la liste ; les mêmes contrôles d'inventaire s'appliquent. Aucun champ de SHA libre ni répertoire de jeu modifié n'est accepté comme substitut à une publication Forgejo.

Les anciennes fonctions de maintenance ont été archivées, avec leurs tests et formulaires, dans [legacy-git-builder](../legacy-git-builder/README.md), hors compilation des applications Publisher. Le tag `publisher/pre-split-2026-12-01` conserve le point de retour complet. Les composants de lecture Git/LFS, de détection/inventaire et de lisibilité restent des candidats au partage concerté ; aucune copie active du moteur de maintenance n'est livrée dans Publisher.

Le site reste un hébergement HTTPS statique. L'adaptateur existant transfère par SSH vers le stockage documenté, vérifie les empreintes via HTTPS et met l'index en dernier ; il ne s'agit pas d'une validation d'accès SFTP. L'accès réel, les clés opérationnelles, l'adoption commune et le raccordement Launcher restent à prouver. Cette refonte ne lance aucune publication réelle.
