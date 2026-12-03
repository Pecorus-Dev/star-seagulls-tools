# Connexion Forgejo intégrée

La connexion se configure directement dans l'étape Connexion du fil d'Ariane, affichée si au moins une source utilise Forgejo. Elle n'est plus proposée dans les paramètres sous forme de fenêtre séparée.

Les deux parties sont présentées côte à côte : adresse/identifiants avec choix du jeton immédiatement visible, puis choix du dépôt, propriétaire non éditable et case Mémoriser. La connexion automatique reste disponible sans aide accolée. Les choix sont verrouillés après passage à la sélection des sources ; revenir à Connexion pour les changer.

Se connecter et Actualiser les dépôts utilisent uniquement la liste paginée de l'API Forgejo (`GET /api/v1/user/repos`). Le propriétaire et le nom viennent des métadonnées retournées. Une liste vide, un accès refusé ou une pagination incohérente ne valide pas de dépôt. Sans choix mémorisé retrouvé dans la réponse, le dépôt doit être sélectionné explicitement.

Suivant vérifie l'identité du dépôt choisi par API et sa concordance avec l'origine SSH attendue du jeu, puis charge les publications et les références Git. Choisir un autre dépôt accessible ne contourne pas cette vérification. La liste de dépôts ne récupère pas les publications, les fichiers LFS ou le contenu du jeu.

Mémoriser conserve l'autorisation dans le Gestionnaire d'identifiants Windows et la destination dans le profil privé. Sans mémorisation, les informations sont conservées seulement en mémoire pendant la session. Si une autorisation de cette même destination était déjà enregistrée, la validation sans mémorisation l'oublie et retire sa configuration locale. Les autres destinations ne sont pas supprimées. Les secrets ne font pas partie des champs du brouillon, ni des journaux ; changer de serveur ne réutilise pas automatiquement un accès de l'ancien serveur.

Le nombre de publications trouvées apparaît dans le titre Version modifiée à distribuer. La dernière actualisation complète réussie de la session figure à droite du bouton de rafraîchissement. L'actualisation des dépôts et celle des références restent des actions distinctes.

Les débuts et fins d'action du journal portent un intitulé de traitement. Les contrôles de fichiers du candidat sont étiquetés Patch suivi du tag choisi, au lieu de Version modifiée. Tout décocher est retiré de Contenu du patch ; la case d'en-tête reste disponible.

Les tests utilisent des réponses HTTP synthétiques : pagination et propriétaires, absence de requêtes de publications pendant une lecture de dépôts, refus d'accès, métadonnées invalides, accès de session sans fichier enregistré, champs secrets effacés de l'interface et invalidation en changeant de serveur. Les parcours graphiques vérifient les tailles 100 à 250 %. Ces tests ne constituent pas une mesure de temps de réponse du serveur réel ni une validation de ses permissions particulières.
