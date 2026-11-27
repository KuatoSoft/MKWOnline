<p align="center"><img src="src/MkwOnline.App/Theme/AppIcon.svg" width="96" alt=""></p>

<h1 align="center">MKW Online</h1>

<p align="center">Host or join online games of the Mario Kart World PC port with friends, for free.<br>
<i>Héberger ou rejoindre une partie en ligne du portage PC de Mario Kart World, entre amis, gratuitement.</i></p>

<p align="center"><a href="#english">English</a> · <a href="#français">Français</a></p>

---

## English

**MKW Online** links players' PCs with [ZeroTier](https://www.zerotier.com/): the game sees them on the same local network and starts a LAN game. One app, for the host and for players.

- **Host**: create a game in one click; you approve every player yourself (never automatic), you can remove or ban.
- **Join**: with the game code, the list of open games, or the "Join" button on the Discord card.
- **"Game only" protection**: on by default, only game traffic flows between players.
- **Discord** (optional): sign in with Discord, one card per game in the `#parties` channel.
- **Portable**: everything stays in the app folder (`data\`, `logs\`), nothing in AppData.
- **Signed automatic updates**: each new version's signature is checked before installing, never during a game.
- 6 languages: English, Français, Deutsch, Italiano, Español, Português (Brasil).

### Install

1. Download the latest `MKW-Online-X.Y.Z.zip` from [**Releases**](../../releases/latest).
2. Unzip it anywhere (for example `C:\Games\MKW Online`), not in "Program Files".
3. Run `MKW Online.exe`: the setup guide walks you through it (language, Discord, ZeroTier, firewall, game).

Windows may show "Windows protected your PC" (SmartScreen) because the exe has no paid certificate: **More info → Run anyway**.

If something goes wrong, send the `logs\` folder **privately** on the project's Discord server, never in a public issue: it contains no password or token, but it does contain your Discord name and game IDs.

---

## Français

**MKW Online** relie les PC des joueurs avec [ZeroTier](https://www.zerotier.com/) : le jeu croit qu'ils sont sur le même réseau local et lance une partie en LAN. Une seule appli, pour l'hôte comme pour les joueurs.

- **Héberger** : crée une partie en un clic ; tu acceptes chaque joueur toi-même (jamais d'entrée automatique), tu peux retirer ou bannir.
- **Rejoindre** : avec le code de la partie, la liste des parties ouvertes, ou le bouton « Rejoindre » de la carte Discord.
- **Protection « seulement le jeu »** : active d'office, entre joueurs seul le trafic du jeu passe.
- **Discord** (facultatif) : connexion avec Discord, une carte par partie dans le salon `#parties`.
- **Portable** : tout reste dans le dossier de l'appli (`data\`, `logs\`), rien dans AppData.
- **Mises à jour automatiques et signées** : l'appli vérifie la signature de chaque nouvelle version avant de l'installer, et ne s'installe jamais pendant une partie.

### Installer

1. Télécharge le dernier `MKW-Online-X.Y.Z.zip` dans l'onglet [**Releases**](../../releases/latest).
2. Dézippe-le où tu veux (par exemple `C:\Jeux\MKW Online`), pas dans « Program Files ».
3. Lance `MKW Online.exe` : l'assistant te guide (langue, Discord, ZeroTier, pare-feu, jeu).

Windows peut afficher « Windows a protégé votre PC » (SmartScreen), car l'exe n'a pas de certificat payant : **Informations complémentaires → Exécuter quand même**.

En cas de bug, envoie le dossier `logs\` **en privé** sur le serveur Discord du projet, jamais dans une issue publique : il ne contient ni mot de passe ni token, mais ton pseudo Discord et les identifiants de tes parties.

---

## Development · Développement

- C# / .NET 10 / WPF. `dotnet build`, `dotnet test`. Code layout (in French): [docs/DEVELOPPEMENT.md](docs/DEVELOPPEMENT.md).
- Discord relay (Cloudflare Worker + D1, free tier): [relay/README.md](relay/README.md). Everyone hosts **their own** relay.
- Publishing a version (in French): [docs/PUBLICATION.md](docs/PUBLICATION.md). Reporting a vulnerability: [SECURITY.md](SECURITY.md).

## License · Licence

[MIT](LICENSE).

Fan project, **not affiliated with Nintendo**. Mario Kart is a trademark of Nintendo. MKW Online contains no game files: you need to own the game and its PC port.
*Projet de fans, **non affilié à Nintendo**. Mario Kart est une marque de Nintendo. MKW Online ne contient aucun fichier du jeu.*
