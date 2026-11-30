# Vecteur public de signature — uniquement test synthétique

`payload.txt` contient les octets exacts signés, sans saut de ligne final. `valid.json` doit être accepté par une vérification ECDSA P-256/SHA-256 P1363 utilisant `public.pem` et l'identité `fixture-key`. La clé privée n'est ni conservée ni publiée ; cette clé publique ne doit jamais devenir une clé de confiance de production.

`tampered.json` modifie le payload sans modifier la signature : rejet attendu. `wrong-key-id.json` doit être rejeté avant vérification par un lecteur qui exige `fixture-key`. Une autre clé publique ne doit pas accepter `valid.json`. Ces vecteurs testent seulement la couche signature ; le texte signé n'est pas un index/manifeste de distribution.

Les tests génèrent aussi un paquet et des index beta/stable synthétiques privés (avec expiration future à la date d'exécution). Ils couvrent expiration, révision rejouée, retour de build, approbation du mauvais paquet, publication interrompue et promotion identique. Ne pas transférer ces fixtures au site public.
