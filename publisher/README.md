# Build Publisher — Windows local

Application native C# / Windows Forms, moteur .NET 8 indépendant, sans dépendance NuGet applicative. Le choix utilise les SDK/runtime disponibles sur le poste, OpenSSH et Git existants ; aucune interface hébergée, copie du jeu ni extraction de `.pak` n'est nécessaire. Les archives modifiées sont transférées entières.

**État : réalisation locale et parcours guidé, aucune distribution publique autorisée.** Le mainteneur a validé le contrat livré, transmis au Coordinateur Neo. Les tests ne prouvent ni raccordement du Launcher 0.1.8, ni recette du jeu, ni accès Web, ni qualification de la référence Steam. Les métadonnées de la copie ReadOnly déclarent le build Steam `26399053` ; cette détection reste distincte de sa qualification.

## Compiler et lancer

Depuis le worktree Tools, avec le SDK .NET 8 (le `global.json` fixe la famille de SDK), Git et le runtime Windows Desktop .NET 8 :

```powershell
dotnet build publisher/Publisher.Windows/Publisher.Windows.csproj -c Release
& ./publisher/Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe
```

L'exécutable est dépendant du runtime Windows Desktop, pas autonome. Pour produire un dossier de livraison local :

```powershell
./publisher/publish.ps1
```

Le script prépare aussi `publisher-tools.json`, avec les chemins locaux de Git et d'OpenSSH détectés sur le poste. Conserver ce fichier avec l'exécutable et ses DLL : l'Explorateur n'hérite pas nécessairement du PATH du terminal ou de Codex. Publisher lance désormais les exécutables par leurs chemins absolus, avec repli sur le PATH et les emplacements d'installation habituels. Il complète uniquement l'environnement du processus Git pour ses outils auxiliaires, sans modifier le PATH utilisateur/système. Les entrées relatives du PATH ne servent pas à chercher Git dans le dossier du jeu. En cas d'outil ou de clone absent, le message distingue les deux situations.

Cette configuration décrit le poste de préparation et ne contient ni clé ni contenu du jeu. Elle n'est pas destinée au launcher des joueurs ou au serveur Web. Si les outils changent d'emplacement et qu'aucune installation habituelle n'est disponible, préparer de nouveau le dossier Publisher avec ce script. Pour livrer dans un nouveau dossier en préservant une instance ouverte : `./publisher/publish.ps1 -OutputDirectory .publisher/app-git-fix`.

Vérification reproductible (aucun service ni jeu lancé, aucune connexion réseau des tests) :

```powershell
dotnet run --project publisher/Publisher.Tests/Publisher.Tests.csproj -c Release
& ./publisher/Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe --smoke-test
git diff --check
```

Chaque exécution des tests crée un dossier privé unique `.publisher/tests-{id}`. Ne pas passer un dossier déjà utilisé : les versions de fixtures sont elles aussi immuables. Le programme affiche chaque contrôle et sort en erreur à la première régression. Les sorties `bin`, `obj`, `.publisher` restent ignorées par Git.

`verify.ps1` teste aussi le formulaire avec la session synthétique `ui-session.json` : progression, retour, liaison du rapport, sauvegarde/reprise, préparation puis invalidation des actions de publication après modification. L'option `--smoke-test --session <fichier>` ferme ensuite l'application et renvoie un code d'échec si le parcours échoue ; elle ne publie rien. Cette exécution injecte des reçus de sources synthétiques ; les commandes Git d'actualisation et le parseur Steam sont testés séparément sur des fixtures locales. Les résultats initiaux sont dans le [compte rendu de validation](../docs/publisher-validation.md) ; l'évolution guidée est décrite dans le [parcours guidé](../docs/publisher-guided-workflow.md).

Dans l'environnement Codex Windows restreint, le SDK peut tenter d'écrire son état de télémétrie/cache hors du workspace. Le script [verify.ps1](verify.ps1) place cet état sous `.publisher` et désactive l'initialisation de télémétrie/certificat ; il ne modifie aucune configuration partagée. Il désactive seulement l'audit NuGet de restauration pour cette vérification sans packages applicatifs. La restauration normale garde ses options habituelles.

## Préparer un paquet

**1. Sources → 2. Version et contenu → 3. Vérifications → 4. Paquet prêt**

1. **Sources.** Les chemins du clone privé et de l'original ReadOnly sont préremplis. Cliquer « Actualiser depuis Forgejo », puis sélectionner le candidat et continuer. L'application récupère les références distantes sans modifier la branche active ni ses fichiers. Elle vérifie que le candidat appartient aux références récupérées, fige les deux commits et récupère les objets LFS correspondants dans le cache Git, sans checkout. Un accès indisponible bloque cette étape ; aucun clone n'est déclaré à jour après un échec. Le candidat n'est pas déplacé par une nouvelle actualisation.
2. **Version et contenu.** Saisir la version et les notes directement dans l'application. Choisir le manifeste complet de la dernière publication de la même lignée Steam, s'il existe ; son build permet de proposer le suivant. La chaîne `previousManifestSha256` doit correspondre à l'historique retenu par le mainteneur. Classer les fichiers dans le tableau : multijoueur, Solo, client et Solo, préserver ou exclure, avec un motif. « À examiner » bloque la préparation. Les détails techniques et le dossier de sortie restent accessibles dans un panneau replié ; un classement JSON existant et un fichier de notes peuvent être importés.
3. **Vérifications.** Cliquer « Vérifier le contenu ». Le moteur vérifie les objets Git/LFS effectifs, l'attestation Steam, les exclusions, les chemins, les empreintes, l'historique et les retraits/restaurations. Le rapport affiche l'état complet, les fichiers conservés et la taille complète du patch. Une attestation absente, un LFS manquant ou un contenu non classé bloque le paquet avec un message. Une détection du build Steam n'est pas une qualification : voir [la procédure](../docs/publisher-steam-qualification.md).
4. **Paquet prêt.** « Préparer le paquet » crée `manifest.json`, `release-notes.fr.md`, `payload/{chemin-jeu}` et un rapport privé, puis affiche version, emplacement, taille et empreinte. La version doit être neuve ; une interruption laisse un `.pending-*` privé à examiner. L'accès à la publication beta reste explicite, avec ses validations propres. Aucune installation du jeu ne doit servir de sortie.

Le fil permet de revenir aux étapes déjà validées. Consulter conserve les résultats ; modifier un choix rend les résultats dépendants à revérifier et désélectionne tout ancien paquet des actions de publication. « Paquets conservés… » ouvre explicitement un paquet vérifié dans une vue distincte, sans le faire passer pour le résultat du brouillon courant.

Les choix et l'étape sont sauvegardés automatiquement après une courte pause et à la fermeture. Au démarrage, « Reprendre ma préparation » restaure le candidat exact et propose les contrôles à refaire. Une nouvelle préparation archive la sauvegarde antérieure ; les paquets ne sont pas effacés. Une seule instance possède un dossier de préparation. Le stockage privé par défaut est `%LOCALAPPDATA%\StarSeagullsPublisher\preparation` ; l'option `--data-directory <dossier privé>` permet un profil distinct. Le dossier contient aussi les notes et règles du brouillon, jamais des clés de publication.

Le manifeste représente le **patch complet par rapport à Steam**, et non le delta de la dernière publication. L'historique cumulatif décrit les anciennes empreintes gérées, même après plusieurs versions. Les retraits exigent une propriété locale prouvée, une empreinte connue, et pour un remplacement une sauvegarde originale compatible. Les originaux ne sont pas redistribués. Une suppression d'original dans le candidat est bloquée en V1. Une transition d'un ancien fichier géré vers `preserve` exige une migration et bloque également.

Le rapport et les sessions peuvent contenir des chemins privés : conserver ces fichiers hors des espaces publics. L'export de rapport est explicite. Le paquet public utilise une liste fermée ; rapports, sessions, sauvegardes automatiques, approbations, attestations d'adoption, recettes et journaux ne sont jamais transférés. Les métadonnées `steamapps` sont désormais exclues automatiquement du patch.

## Publication et promotion

Voir [le contrat proposé](../docs/publisher-contract-draft.md) et [la passation](../docs/publisher-handoff.md). Les boutons deviennent disponibles après préparation/ouverture d'un paquet vérifié, mais aucun transfert ne commence sans documents de prérequis et confirmation du paquet précis. **Aucun document d'adoption ou d'approbation de production n'est fourni avec ce dépôt.** Les justificatifs de fixtures ne sont pas des autorisations réelles.

Le fichier privé `PublicationSettings` désigne `contractFile`, `adoptionFile`, `approvalFile`, `signingKeyFile`, `sshKeyFile`, `acceptanceFile` (ou null) et `betaReceiptFile` (ou null). Les deux clés doivent être hors de tout dépôt et hors du paquet. Les clés ne sont jamais sérialisées ni transférées. Aucune clé opérationnelle n'a été lue pour développer ou tester l'application.

`Adoption` exige le hash exact du contrat adopté, les preuves Launcher/Web/confiance, la référence authentifiée de compatibilité serveur, l'identité/clé publique de signature et le responsable. `PublicationApproval` lie SHA-256 du manifeste, canal, révision et responsable ; la boîte de confirmation montre cette cible exacte. La signature proposée est ECDSA P-256/SHA-256 P1363 sur les octets UTF-8 exacts, revue/adoption et tests croisés indispensables avant usage réel.

L'adaptateur de production cible uniquement le Web documenté, par OpenSSH avec `BatchMode=yes` et `StrictHostKeyChecking=yes`, puis lecture HTTPS sans redirection. L'hôte doit être préalablement connu et authentifié par l'administrateur. L'application ne peut ni accepter une nouvelle clé hôte ni contourner un certificat. Elle transfère par SSH/stdin (protocole SSH, pas bibliothèque SFTP), crée les URL versionnées sans remplacement, vérifie chaque fichier en HTTPS, puis remplace `latest.json` sous verrou `flock` avec contrôle du hash précédent. Linux distant requis : `sh`, `sha256sum`, `cut`, `ln -T`, `mv -T`, `flock`. Ces prérequis et permissions restent à vérifier avec Web Dev.

Une promotion ne transfère aucun contenu versionné : elle revérifie les URL beta, exige le reçu de publication beta et une recette liée au même manifeste/index, puis signe les métadonnées stable. La recette comprend Launcher utilisé, multijoueur, Solo, installation initiale, saut de versions et restauration. Le moteur interdit les builds décroissants et révisions rejouées. La gestion des retours volontaires de canal reste à adopter avec Launcher ; elle n'est pas contournée par le Publisher.

Les journaux privés conservent l'intention validée, les preuves et le dernier checkpoint avant annonce. En cas d'incertitude après renommage, **relire l'index et comparer le hash attendu** au journal ; ne pas forcer un retour arrière. Conserver paquet, signature locale et reçus pour une reprise : une signature ECDSA régénérée n'a pas forcément les mêmes octets. Une correction de contenu exige une nouvelle beta. L'application n'a aucune action de déploiement du serveur DEV, d'installation du jeu ou de gestion des comptes.
