# Référence originale sélectionnée — manifeste de patch

Évolution du 3 décembre 2026 demandée par le mainteneur : Build Publisher considère la baseline choisie comme originale valide en amont. L'absence de `SteamQualification` ne bloque plus la préparation et ne force pas l'essai privé.

## Format

Les nouveaux paquets ordinaires utilisent `star-seagulls.publisher-reference/1`. La structure de `PatchManifest` est conservée, avec `steam: null`, sans `experiment`, et avec `sources` obligatoire :

```json
{
  "sources": {
    "baseline": { "kind": "forgejo", "identity": "<commit exact>", "inventorySha256": "<SHA-256 de l'inventaire effectif>" },
    "candidate": { "kind": "forgejo", "identity": "<commit exact>", "inventorySha256": "<SHA-256 de l'inventaire effectif>" }
  }
}
```

Cet extrait illustre uniquement la provenance, pas un manifeste complet. Pour une capture locale, `kind` vaut `local` et `identity` vaut `local-sha256:<inventorySha256>`. Les fichiers, tailles, empreintes, originaux, historique cumulé, retraits/restaurations et notes restent obligatoires selon les contrôles existants. Aucun build Steam, manifeste Steam, responsable ou date de qualification ne sont inventés.

Les anciens formats Steam qualifiés restent lisibles et leur validation historique demeure stricte. Les paquets expérimentaux existants restent expérimentaux et non publiables : l'outil ne les convertit pas. Une nouvelle préparation normale produit un nouveau paquet immuable. Dans un ancien brouillon privé, **Préparation → Sources avancées → Préparation normale (sans attestation Steam)** permet de quitter explicitement ce mode.

## Contrôles conservés

Publisher fige les commits, vérifie les contenus Git/LFS et leurs inventaires, exige les décisions sur les différences, exclut les données administratives/personnelles et vérifie les empreintes des fichiers préparés. Le prédécesseur doit viser exactement la même baseline et le même inventaire ; le contenu complet et l'historique permettent installation initiale, saut de versions et restaurations contrôlées.

L'attestation Steam et le catalogue `publisher-metadata` ne sont pas consultés dans le parcours normal. Les références externes de l'ancien format restent importables volontairement ; les données importées sont alors contrôlées pour ne pas réutiliser une sélection incohérente. Elles ne constituent plus un prérequis du calcul.

## Publication et passation Launcher/Web

Le moteur prend en charge les signatures, l'historique bêta et la publication simulée de ce nouveau format pour deux références Forgejo. Les paquets locaux/mixtes conservent leur garde d'adoption. Toute publication réelle exige toujours le contrat adopté, les preuves Launcher/Web/confiance et l'approbation du manifeste exact ; la promotion stable exige la recette distribuée.

Launcher/Web doivent adopter et tester `publisher-reference/1` avant son usage réel. Il faut remplacer leurs éventuelles dépendances aux seuls champs `steam` par les identités/inventaires `sources`, et conserver une politique explicite des builds du jeu supportés. `steam: null` ne doit pas signifier « tous les builds acceptés ». Aucun raccordement de ces composants n'est prétendu réalisé ici ; aucune autorisation de transfert réel n'est déduite de la suppression de l'attestation.
