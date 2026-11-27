# MKW Online : publication des versions et mises à jour

> À lire en entier avant de toucher à la publication, au dépôt GitHub ou aux mises à jour.
> Ce projet est **open source** : le code, son historique et les versions sont **publics**.

## 0. Règles absolues

En cas de doute entre aller vite et rester sûr : rester sûr, et demander.

1. **Aucun secret ne s'écrit nulle part** : ni dans un fichier, ni dans un commit, ni dans une issue, ni dans une ligne de commande, ni dans un journal. Les secrets sont : le jeton GitHub, le mot de passe de la clé de signature, la clé privée, les codes de secours GitHub.
2. Le jeton GitHub se colle **uniquement** à l'invite masquée de `publier.ps1 -Upload`. Le mot de passe de la clé se tape **uniquement** dans la fenêtre « Sécurité Windows ».
3. **Ne jamais exporter, copier, déplacer ou supprimer** la clé privée du magasin Windows.
4. **Ne jamais modifier** `tools/update-repo.txt` ni `tools/update-public-key.txt` : les copies déjà distribuées ne se mettraient plus à jour.
5. **Ne jamais désactiver** une vérification (signature, jeton, alerte de version modifiée, contrôle avant commit) pour « débloquer » une publication. Si une vérification échoue : s'arrêter et comprendre.
6. **Dépôt public** : rien de personnel dans le code, les commits, les captures (voir section 4).
7. Une release publiée ne se modifie pas : une erreur se corrige par **une nouvelle version**.

## 1. Vue d'ensemble

```
PC du mainteneur                                    GitHub (public)
┌─────────────────────────────────┐  git push   ┌──────────────────────────────────────┐
│ MKWOnline (code)                │────────────▶│ KuatoSoft/MKWOnline                  │
│                                 │             │   code, docs, historique             │
│ publier.ps1 -Upload             │  jeton      │   onglet Releases :                  │
│   compile, zippe,               │────────────▶│     MKW-Online-X.Y.Z.zip             │
│   SIGNE la fiche de version     │             │     mkwonline-release.json (+ .sig)  │
│   (clé privée locale)           │             └──────────────────┬───────────────────┘
└─────────────────────────────────┘                                │ lecture sans jeton, HTTPS
                                                ┌──────────────────▼───────────────────┐
                                                │ MKW Online chez chaque joueur        │
                                                │   vérifie la signature (clé publique │
                                                │   intégrée), puis l'empreinte du zip │
                                                │   s'installe dans SON dossier        │
                                                └──────────────────────────────────────┘
```

## 2. Le dépôt GitHub

Un seul dépôt **public**, `KuatoSoft/MKWOnline` (dans `tools/update-repo.txt`) : le code et l'onglet Releases.

Réglages à faire une fois (*Settings*) :
- **General → Releases → Enable release immutability** : une release publiée ne peut plus être modifiée.
- **Rules → Rulesets → New ruleset → New branch ruleset** sur la branche par défaut : *Restrict deletions* et *Block force pushes* (l'historique publié ne peut plus être effacé ni réécrit). Le jeton agit au nom du mainteneur : il pourrait pousser du code, mais **jamais faire installer une version non signée** (section 3).
- **Security → Private vulnerability reporting : Enable** (voir `SECURITY.md`).
- **Code security → Secret scanning** et **Push protection** : activés (gratuit pour un dépôt public).

Lien permanent de la dernière version : `https://github.com/KuatoSoft/MKWOnline/releases/latest`.

**Première mise en ligne, avec GitHub Desktop** (une seule fois) :
1. Compte GitHub → *Settings → Emails* : cocher **Keep my email addresses private** et **Block command line pushes that expose my email**. Ainsi, aucun commit ne peut publier un e-mail personnel.
2. GitHub Desktop → *File → Add local repository* → le dossier du dépôt (celui qui contient `MKWOnline.slnx`). Ne jamais ajouter le dossier parent : il contient des documents privés.
3. *Repository → Repository settings → Git config* : laisser la config **locale** du dépôt (auteur `KuatoSoft`, adresse `…@users.noreply.github.com`).
4. Vérifier l'onglet *Changes* : il doit être vide. Un fichier qui y apparaît et qu'on ne connaît pas ne se commite pas.
5. **Publish repository** → nom `MKWOnline`, compte `KuatoSoft`, **décocher « Keep this code private »**.
6. Faire ensuite les réglages ci-dessus (immutabilité, branche protégée, signalement privé, secret scanning).

Le **dépôt** est le dossier qui accueille toutes les versions futures : chaque changement y devient un commit ; chaque version publiée devient une release (onglet Releases), créée par `publier.ps1 -Upload`. Les zips ne vont jamais dans le dépôt.

## 3. Secrets : où ils vivent

| Élément | Où | Secret ? | Utilisé par |
|---|---|---|---|
| Clé privée **« CN=MKW Online Updates »** (ECDSA P-256) | Magasin Windows `Cert:\CurrentUser\My` du PC du mainteneur, **non exportable**, protégée par **mot de passe** | **OUI** | `publier.ps1 -Upload` (Windows demande le mot de passe) |
| Clé publique | `tools/update-public-key.txt`, dans git et dans l'exe | Non | L'outil des joueurs |
| Jeton GitHub **fine-grained** (`github_pat_…`) | Gestionnaire de mots de passe, **jamais dans un fichier** | **OUI** | `publier.ps1 -Upload`, à l'invite masquée |
| Adresse du relais Cloudflare | `tools/relay-url.txt`, **local, hors de git** | Non, mais elle est lisible dans l'exe | La compilation |
| Compte GitHub | Double authentification, codes de secours hors du PC | **OUI** | Le mainteneur |

**Le jeton** : *Settings → Developer settings → Fine-grained tokens*, **seul** dépôt `KuatoSoft/MKWOnline`, permission **Contents : Read and write** (rien d'autre), expiration **30 jours**. `publier.ps1` refuse les jetons classiques (`ghp_…`).

**Pourquoi c'est solide** : un pirate qui volerait le compte GitHub ou le jeton pourrait abîmer les releases (les mises à jour échoueraient), mais **ne pourrait pas faire installer une fausse version** : il lui faudrait aussi la clé privée de ce PC **et** son mot de passe.

**À deux mainteneurs** : un seul PC signe. L'autre pousse son code (pull request), et c'est le PC qui détient la clé qui publie. Ne jamais copier la clé sur un autre PC (elle est d'ailleurs non exportable).

## 4. Ce qui ne doit JAMAIS entrer dans git

Bloqué par `.gitignore` : `bin/`, `obj/`, `data/`, `logs/`, `*.zip`, `tools/relay-url.txt`, `*.pfx`, `*.p12`, `*.pvk`, `*.key`, `*.pem`, `*.cer`, `.env*`, `secrets*.json`, `*token*.txt`, `.claude/`, `CLAUDE.local.md`, `*.log`.

Contrôlé **automatiquement avant chaque commit** par `tools/verifier-avant-commit.ps1` (installé avec `-Installer`) : jetons, clés privées, e-mails personnels, chemins `C:\Users\…`, IP publiques, webhooks et identifiants Discord, sous-domaines Cloudflare réels, tunnels, et l'e-mail de l'auteur (`git config user.email` doit être l'adresse `…@users.noreply.github.com`). `-Tout` contrôle tout le dépôt.

À surveiller en plus, à la main :
- **Données réelles dans les tests** : identifiants ZeroTier (Node ID, Network ID), pseudos Discord, noms de PC. Toujours des valeurs inventées.
- **Données de l'outil** : `data\settings.json`, `data\bans.json` (Node ID des bannis), `logs\journal.txt`. Ne jamais les copier dans le dépôt.
- **Captures d'écran** : faites sans compte connecté ou avec des données neutres ; pas de pseudo, pas d'IP ZeroTier réelle, pas de chemin personnel.

Si un secret a été commité ou poussé : **le révoquer immédiatement** (il reste lisible dans l'historique et des robots lisent GitHub en continu), puis nettoyer l'historique. Ne jamais compter sur la suppression seule.

## 5. Règles des versions

- Numéro `X.Y.Z` dans `<Version>` de `src/MkwOnline.App/MkwOnline.App.csproj`, **toujours strictement plus grand** que la version publiée (le script le vérifie). Petite correction : `Z+1`. Nouvelles fonctions notables : `Y+1`.
- **Chaque version a sa section** `## X.Y.Z` dans `CHANGELOG.md`, en français simple, sans grand tiret. C'est le texte que les joueurs voient après la mise à jour et sur la page de la release. Le script refuse de publier sans elle.

## 6. Publier une version

**Une seule fois sur le PC qui publie** : SDK .NET 10 ; la clé de signature (`tools\nouvelle-cle-signature.ps1`, qui écrit `tools\update-public-key.txt` à commiter) ; `tools\relay-url.txt` avec l'adresse du relais définitif.

1. **Code prêt** : tests verts, section `CHANGELOG.md` écrite, tout est **commité et poussé** sur GitHub (le script vérifie que le code du PC est exactement celui de GitHub).
2. **Fermer MKW Online** (fichiers verrouillés sinon).
3. Dans un terminal **visible** (jamais en arrière-plan) :
   ```powershell
   powershell -ExecutionPolicy Bypass -File publier.ps1 -Upload
   ```
4. Le script :
   - lit la version publiée **sans jeton** et **vérifie sa signature**. Message « ALERTE » : **tout arrêter**, quelqu'un a peut-être touché aux releases ; vérifier le compte GitHub ;
   - demande le **jeton** (coller, Entrée ; rien ne s'affiche, c'est normal) et vérifie : fine-grained, dépôt public, code à jour, version libre ;
   - lance les tests, compile, range `Releases\MKW Online X.Y.Z\` et son zip, met à jour `Mon MKW Online\` (l'outil de ce PC) ;
   - **signe** la fiche de version : Windows demande le **mot de passe de la clé** ;
   - crée la release **en brouillon**, envoie le zip, la fiche et sa signature, publie d'un coup, puis **relit la version depuis l'extérieur sans jeton et revérifie la signature**.

Sans `-Upload`, le script fait seulement la release locale (pour tester, ou donner le zip à la main).

## 7. Comment l'outil d'un joueur se met à jour

1. **Recherche** 15 s après le démarrage, puis **toutes les heures** : deux petits fichiers (la fiche et sa signature), sans compte ni jeton.
2. **Vérifications** : signature de la fiche avec la clé publique intégrée ; nom de fichier attendu ; puis, après téléchargement, **taille et empreinte SHA-256** du zip. Au moindre écart : rien n'est installé, le fichier est supprimé, une ligne va dans `logs\journal.txt`.
3. **Téléchargement en arrière-plan** dans `update\` (dans le dossier de l'outil). La barre du bas affiche « Téléchargement de la version X… 42 % », puis « **Nouvelle version X prête** » et le bouton **« Redémarrer »**.
4. **Installation toute seule, mais hors partie** : seulement quand **aucune partie n'est ouverte** sur ce PC, que **le jeu est fermé** et qu'aucune question n'attend une réponse. Sinon, elle attend (ou le joueur clique « Redémarrer »).
5. **Sur place** : l'exe et `runtime\` en cours sont renommés en `.old`, la nouvelle version prend leur place, l'outil redémarre et supprime les `.old`. **`data\` et `logs\` ne sont jamais touchés.** En cas d'erreur, l'ancienne version est remise.
6. **Après la mise à jour** : un message « MKW Online est à jour (version X) » avec les nouveautés, une seule fois.
7. Une **copie de développement** (sans `runtime\` ou sans clé publique intégrée) ne se met jamais à jour.

Code : `src/MkwOnline.Core/Updates/` (fiche, signature, téléchargement, installation, avec leurs tests) et `src/MkwOnline.App/Services/UpdateService.cs`.

## 8. En cas d'incident

| Situation | Que faire |
|---|---|
| Jeton GitHub exposé (fichier, conversation, capture) | Le **révoquer tout de suite** (*Settings → Developer settings → Fine-grained tokens → Revoke*), en créer un nouveau. |
| « ALERTE : signature invalide » | **Ne rien publier.** Vérifier le compte GitHub (sessions, applications, jetons), changer le mot de passe. |
| PC infecté, ou clé de signature perdue | Considérer la clé comme compromise : en créer une nouvelle (`tools\nouvelle-cle-signature.ps1 -Remplacer`), publier, et **redonner le zip à chaque joueur** (les anciennes copies ne font pas confiance à la nouvelle clé). |
| Version publiée défectueuse | Publier **une nouvelle version** corrigée. |
| Mise à jour qui échoue chez un joueur | Lui demander son dossier `logs\` : les lignes « Mise à jour : … » disent pourquoi. |

## 9. Liste de contrôle avant chaque publication

- [ ] Tests verts
- [ ] Section `## X.Y.Z` dans `CHANGELOG.md`, `<Version>` augmentée
- [ ] `tools\verifier-avant-commit.ps1 -Tout` : rien de sensible
- [ ] Tout est commité **et poussé** ; MKW Online fermé
- [ ] `publier.ps1 -Upload` lancé dans un terminal visible ; jeton et mot de passe saisis **par le mainteneur**
- [ ] « En ligne : version X.Y.Z, signature valide »
