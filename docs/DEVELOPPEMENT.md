# MKW Online : développement

Comment le code est rangé, comment le compiler et où l'outil écrit. Pour publier une version : [PUBLICATION.md](PUBLICATION.md).

## Compiler et lancer

Il faut le SDK .NET 10 (gratuit), et rien d'autre.

Deux fichiers **locaux** (hors de git) se placent dans `tools\` pour compiler la version distribuée :
- `relay-url.txt` : l'adresse de **ton** relais Cloudflare (voir `relay/README.md`). Sans lui, l'adresse se règle dans Réglages.
- la clé publique de signature `update-public-key.txt` est, elle, dans git : sans elle (ou sans `update-repo.txt`), l'outil ne se met jamais à jour.

```
dotnet build
dotnet test
dotnet run --project src/MkwOnline.App
```

## Organisation du code

La règle : **la logique est dans `Core`**, sans interface et testable. **L'interface est dans `App`** et ne fait qu'appeler `Core`.

```
src/
  MkwOnline.Core/            Logique, sans interface graphique
    Validation.cs            Vérifie tout ce qui vient de l'extérieur (ID, IP)
    ZeroTier/
      Models.cs              Types de données (réseaux, membres, pairs) et erreur ZeroTier
      ZeroTierLocal.cs       Service ZeroTier de ce PC (API locale 127.0.0.1, sans PowerShell)
      ZeroTierCentral.cs     Compte ZeroTier de l'hôte (API officielle, HTTPS seulement)
      ZtJson.cs              Lecture des réponses JSON de ZeroTier
    Hosting/
      HostPolicy.cs          Règles de l'hôte : jamais d'acceptation automatique, bannis retirés
    Game/
      GameInstall.cs         Trouver le jeu, son dossier « game », ses mods
      GameLauncher.cs        Lancer le jeu avec la bonne IP (variable MKW_LAN_IP + game\mkw.ini)
    Networking/
      NetworkAdapters.cs     Cartes réseau du PC, choix de la carte utilisée par le jeu
    Storage/
      AppPaths.cs            Où sont rangés les fichiers (dossier data\ à côté de l'exe)
      AppSettings.cs         Réglages (aucun secret)
      BanList.cs             Liste noire de l'hôte, gardée après un redémarrage
      IniFile.cs             Modification ciblée d'un .ini sans toucher au reste
      AtomicFile.cs          Écriture sans risque de fichier à moitié écrit
    Security/
      SecretStore.cs         Coffre de Windows pour le token ZeroTier (chiffré)

  MkwOnline.App/             Interface WPF, au design de la maquette
    App.xaml(.cs)            Démarrage, une seule fenêtre à la fois, thème
    MainWindow.xaml(.cs)     Coquille : barre de titre, menu, barre d'état, messages, actualisation toutes les 4 s
    Theme/
      Colors.Light.xaml      Couleurs du thème clair (valeurs exactes de la maquette)
      Colors.Dark.xaml       Couleurs du thème sombre
      Icons.xaml             Icônes au trait de la maquette (tracés 24 x 24)
      Controls.xaml          Styles : boutons, champs, listes, pastilles, avatars, menu
      UiProps.cs             Contrôle Icon et propriétés jointes (arrondis, couleur d'icône)
      ThemeManager.cs        Suit le mode clair ou sombre de Windows
      Fonts/                 Inter et JetBrains Mono (licence OFL, fichiers joints)
    Services/
      AppServices.cs         État partagé par les écrans (réglages, ZeroTier, lancement du jeu)
      Ui.cs                  Erreurs prévues transformées en messages clairs ; interface IPage
    Views/                   Un fichier par écran
      JoinView               Rejoindre une partie avec son code
      HostView               Héberger : créer, accepter, bannir, terminer
      SettingsView           Dossier du jeu, mod, carte réseau, token
    ViewModels/
      Rows.cs                Lignes affichées dans les listes (textes et couleurs d'état)

tests/
  MkwOnline.Core.Tests/      Tests de Core, rangés comme Core (un dossier par domaine)

tools/
  IconGen/                   Dessine l'icône (hexa) en SVG, .ico et logo XAML → src/MkwOnline.App/Theme/AppIcon.*, AppLogo.xaml
  publication-github.ps1     Signature et envoi d'une version sur GitHub (utilisé par publier.ps1 -Upload)
  nouvelle-cle-signature.ps1 Crée la clé de signature des mises à jour (une seule fois)
  verifier-avant-commit.ps1  Aucun secret ni donnée personnelle dans un commit
```

## Ajouter quelque chose

- **Une couleur** : la même clé dans `Colors.Light.xaml` et `Colors.Dark.xaml`, utilisée en `{DynamicResource Clé}`.
- **Une icône** : un tracé 24 x 24 dans `Icons.xaml`, affiché avec `<ui:Icon Data="{StaticResource Ic.Nom}" />`.

- **Un nouvel écran** : une paire `Views/NomView.xaml` + `.xaml.cs` qui implémente `IPage`, puis une entrée dans `MainWindow.xaml` (liste de navigation et vue).
- **Une nouvelle règle métier** : dans `Core`, dans le dossier de son domaine, avec son test dans le dossier correspondant de `tests/`.
- **Un nouvel appel ZeroTier** : dans `ZeroTierLocal` (ce PC) ou `ZeroTierCentral` (compte de l'hôte). La lecture JSON va dans `ZtJson` ou dans la classe, et chaque ID est vérifié avant l'appel.

## Règles de sécurité à garder

1. Personne n'est accepté sans un clic de l'hôte (`HostPolicy`).
2. Un banni reste banni, même après un redémarrage (`BanList`).
3. Le token ZeroTier ne va que dans le coffre de Windows, jamais dans un fichier (`SecretStore`).
4. Toute IP écrite dans les réglages du jeu est vérifiée (`Validation.TryParseUsableIPv4`) : pas d'injection de lignes dans mkw.ini.
5. Le token n'est envoyé qu'en HTTPS (`ZeroTierCentral`).
6. Pas de PowerShell : tout passe par .NET.
7. Aucun fichier dans AppData, Temp ou un dossier caché : tout va dans le dossier de l'outil (`AppPaths`).

## Publier

`publier.ps1` : tests, compilation, `..\Releases\MKW Online <version>\` + zip (à côté du dépôt), mise à jour de `..\Mon MKW Online\` (l'outil du PC du mainteneur). Avec `-Upload`, publication signée sur GitHub : voir [PUBLICATION.md](PUBLICATION.md).

## Où l'outil écrit

Règle : **tout est dans le dossier de l'outil**. Rien dans AppData, Temp ni un autre dossier caché de Windows.
L'outil doit donc être placé dans un dossier où l'on peut écrire (pas dans Program Files).

| Quoi | Où |
|---|---|
| Réglages de l'outil | `data\settings.json` (à côté de l'exe) |
| Joueurs bannis | `data\bans.json` (à côté de l'exe) |
| Journal (à envoyer en cas de bug) | `logs\journal.txt`, `logs\journal.old.txt` (à côté de l'exe) |
| DLL de WPF | `runtime\` (livrées avec l'exe, chargées par `RuntimeFolder.cs`, jamais décompressées dans Temp) |
| Token ZeroTier | Gestionnaire d'identifiants Windows, `MKWOnline/ZeroTierApiToken` |
| Mode LAN du jeu | `game\mkw.ini` : `[language] lan` et `[hacks] lan_ip`. Sauvegarde dans `mkw.ini.mkwonline.bak` |

## Avancement

Les nouveautés de chaque version sont dans [CHANGELOG.md](../CHANGELOG.md).
