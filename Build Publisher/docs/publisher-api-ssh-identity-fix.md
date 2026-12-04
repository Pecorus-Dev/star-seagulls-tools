# Correspondance entre API et SSH

Correction du message « Le dépôt de l'API ne correspond pas à l'origin SSH attendu du jeu », signalé par le mainteneur après essai de connexion. Base : `edcaa8c94a1ada62cdd59c8acd1032913dc7a3e3`, branche `agent/publisher/build-publisher`, worktree dédié conservé. Le clone du jeu n'a pas été modifié ; seule sa référence origin a été lue pour vérifier l'adresse attendue.

Le contrôle précédent exigeait l'égalité textuelle de l'URL SSH annoncée par l'API et de l'URL attendue. La nouvelle vérification distingue identité du dépôt et route réseau :

- Le nom complet reçu doit correspondre au dépôt sélectionné et au propriétaire/dépôt de l'origin attendu.
- Les formes `ssh://git@forgejo.invalid:22/team/game.git` et `git@forgejo.invalid:team/game.git` sont normalisées ; la casse de l'hôte et le suffixe `.git` ne créent pas de faux désaccord.
- Un port ou hôte interne annoncé par Forgejo est accepté uniquement si le serveur API est celui de l'origin attendu, avec le même dépôt et le même utilisateur SSH. Si les hôtes API et SSH sont tous deux inconnus, la connexion est refusée. Le port de connexion Git n'est pas changé : Git utilise toujours l'origin attendu.
- Avant validation, revue explicite, analyse et préparation, le tag est aussi lu par l'API : son nom et son commit doivent correspondre au tag exact récupéré par Git. Une différence bloque la préparation. Le schéma de cette route a été lu sur l'API installée, sans accéder au dépôt authentifié.

Les erreurs distinguent maintenant mauvais dépôt, adresse SSH désignant un autre dépôt/utilisateur et serveur non confirmé. La valeur SSH effectivement annoncée lors de l'essai du mainteneur n'est pas connue de l'agent ; le correctif couvre les variations plausibles et garde un message ciblé si le désaccord concerne réellement le dépôt.

Validation : **160 contrôles réussis**, compilation Release et smoke tests Windows. Les nouveaux cas utilisent des adresses synthétiques : URL SCP/SSH, port externe/interne, hôtes inconnus, mauvais dépôt/utilisateur, commit API différent de Git et mauvais tag au même commit. Aucun identifiant réel n'a été lu, aucune configuration du jeu/serveur modifiée et aucun paquet publié. L'essai de connexion du compte réel reste à refaire avec l'application corrigée.
