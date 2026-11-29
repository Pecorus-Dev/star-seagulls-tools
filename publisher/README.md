# Build Publisher — Windows local

Application native C# / Windows Forms, moteur .NET 8 indépendant, sans dépendance NuGet applicative. Le choix utilise les SDK/runtime disponibles sur le poste, OpenSSH et Git existants ; aucune interface hébergée, copie du jeu ni extraction de `.pak` n'est nécessaire. Les archives modifiées sont transférées entières.

**État : réalisation locale, contrat de distribution proposé, pas de distribution publique autorisée.** Les tests emploient exclusivement des fixtures synthétiques privées. Ils ne prouvent ni raccordement du Launcher 0.1.8, ni recette du jeu, ni accès Web, ni identité de la référence Steam actuelle.

## Compiler et lancer

Depuis le worktree Tools, avec le SDK .NET 8 (le `global.json` fixe la famille de SDK), Git et le runtime Windows Desktop .NET 8 :

```powershell
dotnet build publisher/Publisher.Windows/Publisher.Windows.csproj -c Release
& ./publisher/Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe
```

L'exécutable est dépendant du runtime Windows Desktop, pas autonome. Pour produire un dossier de livraison local :

```powershell
dotnet publish publisher/Publisher.Windows/Publisher.Windows.csproj -c Release --no-self-contained -o .publisher/app
```

Vérification reproductible (aucun service ni jeu lancé, aucune connexion réseau des tests) :

```powershell
dotnet run --project publisher/Publisher.Tests/Publisher.Tests.csproj -c Release
& ./publisher/Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe --smoke-test
git diff --check
```

Chaque exécution des tests crée un dossier privé unique `.publisher/tests-{id}`. Ne pas passer un dossier déjà utilisé : les versions de fixtures sont elles aussi immuables. Le programme affiche chaque contrôle et sort en erreur à la première régression. Les sorties `bin`, `obj`, `.publisher` restent ignorées par Git.

`verify.ps1` teste aussi le parcours du formulaire avec la session synthétique `ui-session.json` produite par la suite : liaison du rapport, états des boutons, préparation et vérification. L'option `--smoke-test --session <fichier>` ferme ensuite l'application et renvoie un code d'échec si le parcours échoue ; elle ne publie rien. Les résultats et limites observés sont dans le [compte rendu de validation](../docs/publisher-validation.md).

Dans l'environnement Codex Windows restreint, le SDK peut tenter d'écrire son état de télémétrie/cache hors du workspace. Le script [verify.ps1](verify.ps1) place cet état sous `.publisher` et désactive l'initialisation de télémétrie/certificat ; il ne modifie aucune configuration partagée. Il désactive seulement l'audit NuGet de restauration pour cette vérification sans packages applicatifs. La restauration normale garde ses options habituelles.

## Préparer un paquet

1. Sélectionner le clone privé Forgejo et les références Git Steam/candidat. Les références sont immédiatement résolues en commits. Le programme lit leurs objets Git en lot et les objets LFS du cache commun, vérifie SHA-256/taille et refuse pointeurs incomplets, liens, sous-modules et chemins dangereux. Il n'effectue ni checkout ni fetch et ne lit pas les fichiers modifiés de la copie de test active.
2. « Inventorier la base » exporte un inventaire **non qualifié** et son empreinte. Suivre [la qualification Steam](../docs/publisher-steam-qualification.md), puis sélectionner l'attestation JSON privée. Une attestation avec un build inventé ne constitue jamais une qualification : le responsable doit fournir les preuves indépendantes réelles.
3. Fournir un tableau JSON de règles de chemins exacts : `path`, `usage`, `reason`. Usages : `multiplayer`, `solo`, `shared`, `preserve`, `exclude`. Une nouvelle différence sans règle bloque ; un motif de règle vide bloque. Les exclusions administratives/préservation ont priorité. Classer explicitement les comptes, réglages et fichiers personnels dont le nom ne permet pas une exclusion automatique. Les règles font partie de la revue humaine du paquet, pas d'une preuve automatique de redistribuabilité.
4. Choisir, si présent, le manifeste complet de la dernière publication de la même lignée Steam, depuis son paquet conservé/vérifié. La chaîne `previousManifestSha256` doit correspondre à l'historique retenu par le mainteneur. Le moteur ne déduit pas qu'un fichier local est une publication authentifiée : la provenance de cette entrée doit être vérifiée pendant la revue. Une autre base Steam bloque jusqu'à une migration séparée.
5. Fournir version immuable, build client croissant, build minimal Launcher et notes. « Analyser » affiche l'état complet du patch, les fichiers conservés, les changements, les exclusions, les retraits/restaurations et les blocages. La taille indique le téléchargement complet ; un Launcher peut réutiliser les empreintes déjà présentes.
6. « Préparer » produit `manifest.json`, `release-notes.fr.md`, `payload/{chemin-jeu}` et un rapport privé. Le dossier cible ne doit pas exister ; une tentative interrompue laisse son `.pending-*` pour inspection. Ne jamais utiliser une installation de jeu comme sortie. Le moteur interdit les sorties dans ses sources et dans les installations/worktrees de jeu connus.

Le manifeste représente le **patch complet par rapport à Steam**, et non le delta de la dernière publication. L'historique cumulatif décrit les anciennes empreintes gérées, même après plusieurs versions. Les retraits exigent une propriété locale prouvée, une empreinte connue, et pour un remplacement une sauvegarde originale compatible. Les originaux ne sont pas redistribués. Une suppression d'original dans le candidat est bloquée en V1. Une transition d'un ancien fichier géré vers `preserve` exige une migration et bloque également.

Le rapport et les sessions peuvent contenir des chemins privés : conserver ces fichiers hors des espaces publics. L'export de rapport est explicite. Le paquet public utilise une liste fermée ; rapports, sessions, approbations, attestations d'adoption, recettes et journaux ne sont jamais transférés.

## Publication et promotion

Voir [le contrat proposé](../docs/publisher-contract-draft.md) et [la passation](../docs/publisher-handoff.md). Les boutons deviennent disponibles après préparation/ouverture d'un paquet vérifié, mais aucun transfert ne commence sans documents de prérequis et confirmation du paquet précis. **Aucun document d'adoption ou d'approbation de production n'est fourni avec ce dépôt.** Les justificatifs de fixtures ne sont pas des autorisations réelles.

Le fichier privé `PublicationSettings` désigne `contractFile`, `adoptionFile`, `approvalFile`, `signingKeyFile`, `sshKeyFile`, `acceptanceFile` (ou null) et `betaReceiptFile` (ou null). Les deux clés doivent être hors de tout dépôt et hors du paquet. Les clés ne sont jamais sérialisées ni transférées. Aucune clé opérationnelle n'a été lue pour développer ou tester l'application.

`Adoption` exige le hash exact du contrat adopté, les preuves Launcher/Web/confiance, la référence authentifiée de compatibilité serveur, l'identité/clé publique de signature et le responsable. `PublicationApproval` lie SHA-256 du manifeste, canal, révision et responsable ; la boîte de confirmation montre cette cible exacte. La signature proposée est ECDSA P-256/SHA-256 P1363 sur les octets UTF-8 exacts, revue/adoption et tests croisés indispensables avant usage réel.

L'adaptateur de production cible uniquement le Web documenté, par OpenSSH avec `BatchMode=yes` et `StrictHostKeyChecking=yes`, puis lecture HTTPS sans redirection. L'hôte doit être préalablement connu et authentifié par l'administrateur. L'application ne peut ni accepter une nouvelle clé hôte ni contourner un certificat. Elle transfère par SSH/stdin (protocole SSH, pas bibliothèque SFTP), crée les URL versionnées sans remplacement, vérifie chaque fichier en HTTPS, puis remplace `latest.json` sous verrou `flock` avec contrôle du hash précédent. Linux distant requis : `sh`, `sha256sum`, `cut`, `ln -T`, `mv -T`, `flock`. Ces prérequis et permissions restent à vérifier avec Web Dev.

Une promotion ne transfère aucun contenu versionné : elle revérifie les URL beta, exige le reçu de publication beta et une recette liée au même manifeste/index, puis signe les métadonnées stable. La recette comprend Launcher utilisé, multijoueur, Solo, installation initiale, saut de versions et restauration. Le moteur interdit les builds décroissants et révisions rejouées. La gestion des retours volontaires de canal reste à adopter avec Launcher ; elle n'est pas contournée par le Publisher.

Les journaux privés conservent l'intention validée, les preuves et le dernier checkpoint avant annonce. En cas d'incertitude après renommage, **relire l'index et comparer le hash attendu** au journal ; ne pas forcer un retour arrière. Conserver paquet, signature locale et reçus pour une reprise : une signature ECDSA régénérée n'a pas forcément les mêmes octets. Une correction de contenu exige une nouvelle beta. L'application n'a aucune action de déploiement du serveur DEV, d'installation du jeu ou de gestion des comptes.
