# Relais MKW Online (Cloudflare Worker, gratuit)

Le relais sert à :
- **se connecter avec Discord** : vrai pseudo et avatar, membres du serveur seulement, les bannis du serveur sont refusés ;
- publier **une carte par partie** dans le salon `#parties`, avec le bouton « Rejoindre » ;
- donner à l'outil **la liste des parties** et le **salon partagé** (qui est là, avec ses barres de connexion) ;
- dire au joueur **pourquoi** il a perdu l'accès (partie terminée, retiré, banni).

Ce qu'il ne fait jamais : stocker ou partager une IP, exposer un secret à l'outil, mentionner `@everyone`.

## Installation (une seule fois, environ 20 minutes, tout depuis le navigateur)

### 1. Discord : l'application
1. Va sur https://discord.com/developers/applications → **New Application** → nom : `MKW France Online`.
2. **General Information** : copie l'**Application ID** (pour `DISCORD_CLIENT_ID`).
3. **OAuth2** :
   - copie le **Client Secret** (**Reset Secret** si besoin). C'est un secret : ne le colle nulle part ailleurs qu'à l'étape 4 ;
   - **Redirects** → ajoute `https://mkwonline-relay.<ton-sous-domaine>.workers.dev/auth/callback`. L'adresse exacte s'affiche à l'étape 3 : reviens la coller ici.

### 2. Discord : le salon `#parties`
1. Crée un salon textuel `#parties`.
2. Permissions du salon : `@everyone` peut **voir**, mais **pas envoyer de messages**.
3. Paramètres du salon → **Intégrations** → **Webhooks** → **Nouveau webhook** → **Copier l'URL du webhook**. C'est un secret.
4. Copie aussi l'**ID du serveur** : clic droit sur le serveur → **Copier l'identifiant du serveur**. Il faut d'abord activer le mode développeur dans Discord : Paramètres → Avancés.

### 3. Cloudflare : la base et le Worker
1. Crée un compte gratuit sur https://dash.cloudflare.com.
2. **Storage & Databases → D1** → **Create** → nom : `mkwonline`.
   Onglet **Console** : colle tout le contenu de `schema.sql`, puis **Execute**.
3. **Workers & Pages → Create → Worker** → nom : `mkwonline-relay` → **Deploy**.
   Puis **Edit code** : remplace tout par le contenu de `src/index.js` → **Deploy**.
   L'adresse du Worker s'affiche (`https://mkwonline-relay.xxx.workers.dev`) : c'est celle de l'étape 1.3.

### 4. Cloudflare : les réglages du Worker (onglet Settings)
**Bindings** → **Add** → **D1 database** : nom de variable `DB`, base `mkwonline`.

**Variables and Secrets** :

| Nom | Type | Valeur |
|---|---|---|
| `GUILD_ID` | Texte | l'ID du serveur Discord |
| `DISCORD_CLIENT_ID` | Texte | l'Application ID |
| `PUBLIC_URL` | Texte | l'adresse du Worker, sans `/` à la fin |
| `MAX_PLAYERS` | Texte | `10` |
| `DISCORD_CLIENT_SECRET` | **Secret** | le Client Secret |
| `DISCORD_WEBHOOK_URL_FR` | **Secret** | l'URL du webhook du salon des parties en français |
| `DISCORD_WEBHOOK_URL_EN` | **Secret** | facultatif : l'URL du webhook du salon des parties en anglais |
| `STATE_SECRET` | **Secret** | une longue suite de caractères au hasard (40 ou plus) |

**Triggers** → **Cron Triggers** → **Add** → `*/5 * * * *` : ménage toutes les 5 minutes.

### 5. Vérifier
Ouvre l'adresse du Worker : la page doit afficher « Relais MKW Online. ».
Ensuite, dans l'outil : Réglages → **Relais** → colle l'adresse du Worker → **Se connecter avec Discord**.

## Sécurité, en bref
- Les secrets ne sont que dans Cloudflare. L'outil ne connaît que l'adresse publique du Worker.
- Connexion : OAuth Discord, puis retour vers l'outil sur `127.0.0.1`. Le paramètre `state` est signé et expire au bout de 10 minutes.
- Le relais ne garde que l'empreinte (SHA-256) des jetons de connexion, qui expirent au bout de 30 jours.
- Anti-spam : une partie ouverte par personne, une nouvelle carte toutes les 2 minutes au plus, aucune mention, textes nettoyés et limités.
- Salon partagé : l'hôte n'envoie que des Node ID et des barres. Les pseudos viennent des comptes Discord liés, donc l'hôte ne peut pas les inventer.
- Limite connue : un compte peut déclarer n'importe quel Node ID comme le sien. Le nom affiché à l'hôte est donc indicatif, et l'hôte accepte toujours lui-même : jamais d'acceptation automatique.
