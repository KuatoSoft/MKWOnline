# Sécurité · Security

## Signaler une faille · Reporting a vulnerability

Merci de **ne pas** ouvrir d'issue publique pour une faille. Utilise le bouton **« Report a vulnerability »**
de l'onglet *Security* du dépôt (signalement privé GitHub), ou écris en message privé sur le serveur Discord du projet.

*Please do **not** open a public issue for a vulnerability. Use the **"Report a vulnerability"** button in the repository's Security tab.*

## Ce que l'outil garantit · What the tool guarantees

- **Mises à jour signées** : chaque version publiée est décrite par une fiche signée (ECDSA P-256) avec une clé privée
  qui ne quitte jamais le PC du mainteneur. L'outil refuse toute fiche dont la signature ne correspond pas à la clé publique
  intégrée (`tools/update-public-key.txt`), puis refuse tout zip dont la taille ou l'empreinte SHA-256 diffère de la fiche.
- **Aucune acceptation automatique** : personne n'entre dans une partie sans un clic de l'hôte. Un banni reste banni.
- **Secrets** : le token ZeroTier et la connexion Discord sont chiffrés dans le Gestionnaire d'identifiants de Windows,
  jamais dans un fichier. Le journal (`logs\journal.txt`) n'en contient aucun.
- **HTTPS seulement** pour ZeroTier Central, le relais et GitHub.
