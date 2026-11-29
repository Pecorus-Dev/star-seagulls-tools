# Proposition testable Publisher / Launcher / Web — draft 1

**Non adopté. Aucune autorisation de distribution.** Ce document concrétise les exigences des références Web lues le 29 novembre 2026 : `DEPLOYMENT.md`, `docs/launcher-contract.md`, `docs/client-distribution-proposal.md`, `docs/operations.md`, `docs/coordination-web.md`. Le plan canonique est [Build Publisher](https://chatgpt.com/space/page_4e5e38756dcc819188d37cb9336c001b), statut `done` = planification terminée. L'implémentation ne change aucun composant Launcher/Web ni leur contrat actif.

## Objets et chaîne de confiance proposés

Les [types C#](../publisher/Publisher.Core/Models.cs), les [schémas machine](publisher-schemas/distribution.schema.json) et les validateurs du moteur forment une proposition revue conjointement avant adoption. JSON UTF-8, noms camelCase, entiers de build/révision positifs, SHA-256 hexadécimaux minuscules. Les octets exacts stockés sont signés ; aucun tri JSON ou réencodage chez le vérificateur. Le parser du Launcher devra refuser les clés dupliquées, champs inconnus, tailles excessives et dépassements numériques. Le Publisher charge des documents locaux de confiance ; son parseur strict refuse les champs inconnus mais ne constitue pas un parseur de métadonnées réseau complet pour le joueur.

| Objet | Emplacement et rôle |
| --- | --- |
| Index signé | `/updates/client/{beta|stable}/latest.json` : enveloppe contenant `ChannelIndex` |
| Manifeste | `/updates/client/versions/{version}/manifest.json` : octets UTF-8, SHA-256 authentifié par l'index |
| Signature du manifeste | Même dossier, `manifest.signature.json` : enveloppe de ces mêmes octets |
| Notes | `release-notes.fr.md`, hash inclus dans le manifeste |
| Fichiers | `payload/{chemin-jeu}` sous le dossier versionné ; hash/taille inclus dans le manifeste |
| Compatibilité serveur | Hash authentifié dans l'index, document et route à adopter avec les responsables ; Publisher ne fabrique aucune déclaration de serveur compatible |

L'enveloppe comporte exactement `algorithm = ECDSA-P256-SHA256-P1363`, `keyId`, `payload` (base64 standard des octets UTF-8 signés) et `signature` (base64 de `r || s`, 32 octets chacun, soit 64 octets). SHA-256 est l'algorithme de hachage ECDSA ; clé NIST P-256 ; clé publique PEM SubjectPublicKeyInfo. Le contenu manifeste reste indépendant du canal : la promotion signe un nouvel index `channel: stable` qui référence le même manifeste. Cette enveloppe n'est pas une décision d'adoption du format Web historique et ne doit pas être présentée comme déjà supportée par le Launcher.

Le Launcher devra embarquer une racine de confiance, contrôler la clé/algorithme exacts, la signature, produit/canal/expiration, les compteurs monotones, l'origine HTTPS fixe sans redirections, puis la chaîne d'empreintes. Le manifeste contient la référence Steam attestée et le commit Forgejo ; l'index relie le hash de compatibilité du serveur ciblé. Les notes et fichiers sont couverts transitivement. L'inventaire complet de baseline reste privé ; son digest figure dans l'attestation. Une future distribution d'inventaires originaux doit les ajouter explicitement à la chaîne authentifiée.

Les métadonnées expirent au plus tard 24 heures après l'émission dans cette proposition ; l'interface demande 12 heures. Révisions strictement croissantes par canal, build client non décroissant. Les révisions/builds doivent rester dans la plage entière exacte commune aux clients retenus. Le renouvellement d'un index vers le même manifeste nécessite une nouvelle révision et une approbation. Le Publisher interdit les retours de build ; les transitions volontaires beta → stable plus ancien demandent une politique Launcher séparée et ne sont pas fournies par ce draft.

**Limites de confiance à résoudre avant adoption :** organisation du renouvellement, racine et rôles de clés, rotation/révocation/récupération, persistance des compteurs et ancien état installé, durée de tolérance hors ligne, preuve/signature et identité du serveur multijoueur, compatibilité exacte, plafond des tailles et nombres JSON, évaluation cryptographique croisée. Le fichier d'adoption local n'implémente pas la rotation des clés : il en exige une preuve d'organisation/revue. Les preuves ne sont pas vérifiées auprès d'une autorité externe par l'outil. Les responsables doivent les examiner ; aucun champ de texte ne prouve à lui seul l'intégration.

## État complet, propriété et restauration

`PatchManifest.schema` vaut `star-seagulls.publisher-draft/1`, produit `client`. Il contient version/build/minLauncherBuild, attestation Steam (`commit`, digest d'inventaire, AppID/build et manifestes de dépôts, preuves/responsable/date), URL Forgejo privée, commit candidat, hash du manifeste précédent, fichiers complets, historique cumulatif et retraits.

`files` contient chaque différence distribuable candidat vs Steam, y compris un fichier identique à la publication précédente. Chaque entrée précise chemin, usage (`multiplayer`, `solo`, `shared`), opération (`add` ou `replace`), taille, empreinte cible, empreinte originale ou null, URL relative `payload/{path}`. Aucune suppression d'original Steam n'est proposée en V1. Les variables joueur utilisent une règle `preserve` et ne figurent pas dans la liste de patch. Les comptes/bases/sauvegardes n'y figurent jamais. La revue doit exclure les données privées dont les noms ne sont pas identifiables automatiquement.

`managedHistory` est l'union cumulative des chemins ayant appartenu au patch et de leurs empreintes connues, avec l'original attendu ou null. Elle est transmise de version en version ; ne pas la remplacer par le seul diff de la dernière publication. `retirements` contient les chemins historiques absents de l'état cible. Un ancien remplacement produit `restore-original` et un ancien ajout `remove-owned-addition`. Les retraits répétés sont idempotents : un original conforme est déjà restauré, un ajout absent est déjà retiré.

Le Launcher doit comparer l'état installé **local authentifié et journalisé**, la cible complète et le contenu local. L'appartenance à l'historique distant ou un hash connu ne prouve pas seule la propriété d'un fichier local. Un retrait exige propriété locale démontrée et empreinte dans `allowedCurrentHashes`. Toute autre modification locale est un conflit. Une restauration exige une sauvegarde dont le SHA-256 correspond exactement à `originalSha256` de la même baseline. Aucune suppression aveugle, aucune restauration depuis un autre build. Les sauts de versions utilisent l'historique cumulatif et le journal installé ; une installation fraîche installe directement tous les fichiers de `files`.

Une règle `preserve` appliquée à un chemin anciennement géré est bloquée : décider la migration de propriété avant redistribution. Une migration Steam est également bloquée en V1, car elle change la signification des originaux et sauvegardes. Le Launcher doit empêcher toute écriture pendant jeu/serveur localhost actifs, vérifier l'espace temporaire et journaliser sauvegardes/remplacements/retraits avec récupération en cas d'interruption. Le simulateur `RestorationPolicy` exprime seulement la décision ; il n'installe et ne supprime aucun fichier.

## Publication et reprise

Ordre : validation du SHA-256 précis → signature → transfert immuable de la liste publique fermée → vérification HTTPS de chaque hash → index signé temporaire → remplacement atomique du seul index de canal. Chaque création versionnée est exclusive et idempotente seulement si ses octets correspondent. Le transport SSH vérifie également le hash sur l'hôte avant création. Une erreur avant l'index laisse l'annonce antérieure. Les canaux launcher restent entièrement indépendants.

Le remplacement d'index utilise `flock` et comparaison du hash précédent. Tous les éditeurs doivent employer ce verrou. Un éditeur externe ignorant ce protocole peut toujours créer une concurrence ; Web Dev doit réserver/organiser l'écriture. Les clés hôte SSH sont épinglées au préalable, les vérifications HTTPS n'acceptent pas les redirections ni les erreurs de certificat. Aucune copie complète du dépôt, du jeu, des clés ou des rapports privés n'est transférée.

Un échec après le renommage peut laisser une annonce réussie sans reçu local : c'est un état **incertain**. Conserver le journal privé contenant le hash de l'index attendu, relire l'URL et réconcilier ; ne pas republier avec la même révision ni effacer la version. Une tentative partielle ne doit pas être « corrigée » sous la même URL avec d'autres octets. Retenter les mêmes octets est possible avant annonce ; pour corriger un contenu, préparer une nouvelle beta.

La signature ECDSA du manifeste est conservée localement après création : l'algorithme peut produire des signatures différentes pour les mêmes octets. Une reprise doit conserver ce fichier, sous peine de refus d'immuabilité. Stable revérifie tous les objets beta et cette signature sans aucun réenvoi ; seul l'index stable change. La recette lie le hash du manifeste, le hash du reçu/index beta, la version de Launcher et les résultats multijoueur/Solo/installation/saut/restauration. Les résultats restent déclaratifs tant que les responsables n'ont pas effectivement exécuté les scénarios.

## Documents privés de contrôle

Les modèles machine sont dans `Models.cs` et `PublicationSettings` dans `PublisherForm.cs`. Ils restent privés et hors des uploads.

| Type | Champs obligatoires (camelCase) |
| --- | --- |
| `Adoption` | `schema: star-seagulls.publisher-adoption/1`, `contractSha256`, `launcherEvidence`, `webEvidence`, `trustEvidence`, `compatibilitySha256`, `keyId`, `publicKeyPem`, `approvedBy` |
| `PublicationApproval` | `manifestSha256`, `channel`, `revision`, `approvedBy` |
| `Acceptance` | `manifestSha256`, `distributedBetaIndexSha256`, `launcherEvidence`, `multiplayer`, `solo`, `initialInstall`, `skipUpdate`, `restoration`, `approvedBy` |
| `PublicationReceipt` | `channel`, `manifestSha256`, `indexSha256`, `at`, `approvedBy` (produit après lecture confirmée) |
| `PublicationSettings` | `contractFile`, `adoptionFile`, `approvalFile`, `signingKeyFile`, `sshKeyFile`, `acceptanceFile`, `betaReceiptFile` (les deux derniers null pour première beta) |

L'approbation de développement dans le plan n'est pas un `PublicationApproval`. Aucun fichier prérempli « approuvé » réel n'est fourni.

## Validation croisée attendue

Les tests console génèrent des vecteurs de signature publics (payload exact, enveloppe et clé publique) dans leur dossier privé et testent signature valide/altérée/mauvaise clé/mauvais keyId. Ils ne conservent pas la clé privée de fixture. Les vecteurs partageables versionnés se trouvent dans [publisher-vectors](publisher-vectors/README.md).

Avant adoption, Launcher doit reproduire ces vecteurs et les cas : mauvaise signature/clé/algorithme, canal/produit erronés, index expiré, rejoué ou descendant, manifeste/hash/taille altérés, fichiers absents, origine/redirection inattendues, chemins Windows et casse, fichier local inconnu, sauvegarde incompatible, première installation et saut de versions avec Solo, interruption et récupération. Web doit tester droits/création exclusive, verrou et remplacement atomique, HTTPS public, conservation des versions et lecteur Web selon le contrat adopté. Aucun vecteur ni fixture sur le site public.
