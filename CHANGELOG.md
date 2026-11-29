# Changelog · Nouveautés

One section per published version, newest first. Each section has an `### English` part and a `### Français` part:
`publier.ps1 -Upload` puts both on the release page, and the app shows the player the part in their language after an update.

Une section par version publiée, la plus récente en haut, avec une partie `### English` et une partie `### Français`.
Français simple, sans grand tiret.

## 1.0.1

### English
- Fixed a crash when the app closed while minimized (for example after "Keep, I'm still playing").
- No more sound for nothing: not after removing or refusing a player, and not when a player's connection drops for a few seconds.
- Your network setting in the game (Automatic, Ethernet, ZeroTier) is put back exactly as it was after a game.
- A player who asks to join a paused game is now told the game is paused.

### Français
- Correction d'un plantage à la fermeture quand l'outil était réduit (par exemple après « Garder, je joue encore »).
- Plus de son pour rien : ni après avoir retiré ou refusé un joueur, ni quand la connexion d'un joueur décroche quelques secondes.
- Ton réglage réseau dans le jeu (Automatique, Ethernet, ZeroTier) est remis exactement comme avant après une partie.
- Un joueur qui demande à rejoindre une partie en pause est maintenant prévenu qu'elle est en pause.

## 1.0.0

### English
- First public version: host or join an online game with ZeroTier, in 6 languages.
- Setup guide, "game only" protection on by default, Discord card, bans, ping between players.
- Clean folder: `data\`, `logs\`, `runtime\`, nothing in AppData or Temp.
- Signed automatic updates, installed in the app folder, never during a game.

### Français
- Première version publique : héberger ou rejoindre une partie en ligne avec ZeroTier, en 6 langues.
- Assistant de départ, protection « seulement le jeu » active d'office, carte Discord, bannis, ping entre joueurs.
- Dossier propre : `data\`, `logs\`, `runtime\`, rien dans AppData ni dans Temp.
- Mises à jour automatiques et signées, installées dans le dossier de l'outil, jamais pendant une partie.
