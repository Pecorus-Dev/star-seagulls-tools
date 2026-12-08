# Version et paquet précédent

L'étape **Version et notes** propose le nom du tag de la publication Forgejo sélectionnée. Le préfixe `v` numérique est retiré et les lettres deviennent minuscules pour respecter les chemins du contrat. Un tag incompatible exige un nom explicite ; il n'est pas tronqué. Avec une version modifiée provenant uniquement d'un dossier local, le nom reste à renseigner.

En essai privé, `v0.1.0-beta.1` propose `0.1.0-beta.1-test.1`. Les dossiers et fichiers déjà réservés dans le dossier privé des paquets font avancer l'itération. Une retouche du brouillon conserve le nom proposé tant qu'il est disponible. Un nom personnalisé reste conservé. Une version normale conserve `0.1.0-beta.1`, sans suffixe d'essai. Aucun paquet existant n'est écrasé.

## Historique automatique

Le résumé **Paquet précédent** remplace la saisie manuelle dans le parcours principal. Le build interne est calculé à partir du prédécesseur, indépendamment du suffixe d'essai.

- **Essai privé / sources locales :** recherche des manifestes directement sous le dossier privé des paquets. Seuls une baseline et un inventaire identiques, dans le même mode, sont compatibles. Le dernier maillon se déduit des empreintes de filiation, pas de la date des dossiers. Le contenu du paquet retenu est vérifié. Plusieurs branches demandent un choix explicite ; ce choix est conservé après Suivant et revérifié à la reprise.
- **Préparation publiable :** lecture HTTPS de `beta/latest.json`, puis du manifeste versionné et de sa signature. Vérification avec la clé publique de l'accord de confiance adopté et le contrat correspondant. Un paquet local préparé n'est jamais assimilé à une bêta publiée.
- **Premier paquet :** affiché automatiquement seulement lorsque l'historique local est vide, ou que le site répond explicitement que l'annonce bêta est absente. Une panne réseau, un document illisible, une signature invalide ou un historique incompatible demandent une résolution explicite.

Les détails techniques permettent de choisir un manifeste local ou de déclarer un premier paquet. Cette déclaration est présentée comme manuelle ; elle ne prouve pas l'absence de bêta publique. Le service de publication vérifie encore la filiation effective avant toute annonce réelle. Un manifeste externe manuel doit accompagner un paquet local complet vérifiable.

Le contrat public et l'accord de confiance sont sélectionnables dans ces détails. Leurs chemins sont mémorisés dans `history-settings.json` du profil privé. La lecture d'historique ne nécessite aucune clé privée, aucun accès SSH et n'envoie aucun contenu du jeu. Sans ces prérequis adoptés, la recherche publique reste explicitement non vérifiée. Le choix reste indépendant de Git Builder. Le format local/mixte demeure à adopter avec Launcher/Web avant distribution.

Avant analyse et préparation, Publisher revérifie l'annonce bêta ou les maillons locaux, le manifeste retenu, le contexte de sources et l'absence de collision de version. Un changement impose une actualisation et un nouveau rapport. Les annonces expirées peuvent servir d'historique signé ; elles ne constituent pas une nouvelle autorisation de publication.

## Diagnostic et vérifications

Les tests synthétiques couvrent les itérations, collisions, noms personnalisés, historiques parallèles, empreintes incompatibles, contenu précédent absent, annonce signée, mauvaise clé, mauvais canal, routes étrangères, empreintes altérées et erreurs réseau. Le parcours Windows prépare un premier essai, propose le suivant et conserve un choix explicite de branche.

La mise à l'échelle utilise la ligne déclarée des listes masquées ; une position calculée indisponible ne doit pas servir d'index. Les parcours complets vérifient les tailles 100, 125, 150, 175, 200 et 250 %. Les erreurs inattendues de la boucle graphique produisent un fichier privé `diagnostics/error-*.json` avant arrêt contrôlé : types d'exception et méthodes, sans message brut ni argument susceptible de contenir un secret. Le fichier n'est pas envoyé. Le prochain démarrage reprend la dernière sauvegarde disponible, avec revérification des sources.
