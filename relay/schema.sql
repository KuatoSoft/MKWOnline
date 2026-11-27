-- Base D1 du relais MKW Online (gratuite). À appliquer une fois :
--   npx wrangler d1 execute mkwonline --remote --file=schema.sql

-- Connexions Discord : on ne garde que l'empreinte (SHA-256) du jeton, jamais le jeton lui-même.
CREATE TABLE IF NOT EXISTS sessions (
  token_hash  TEXT PRIMARY KEY,
  user_id     TEXT NOT NULL,
  username    TEXT NOT NULL,
  avatar      TEXT,
  created_at  INTEGER NOT NULL,
  expires_at  INTEGER NOT NULL
);

-- Lien compte Discord <-> PC (Node ID ZeroTier) : l'hôte voit le vrai pseudo et l'avatar de qui demande à entrer.
CREATE TABLE IF NOT EXISTS nodes (
  node_id     TEXT PRIMARY KEY,
  user_id     TEXT NOT NULL,
  username    TEXT NOT NULL,
  avatar      TEXT,
  updated_at  INTEGER NOT NULL
);

-- Parties ouvertes. host_user_id UNIQUE : une seule partie ouverte par personne (anti-spam).
CREATE TABLE IF NOT EXISTS parties (
  network_id    TEXT PRIMARY KEY,
  host_user_id  TEXT NOT NULL UNIQUE,
  host_name     TEXT NOT NULL,
  host_avatar   TEXT,
  name          TEXT NOT NULL,
  mode          TEXT NOT NULL,
  lang          TEXT NOT NULL DEFAULT 'fr',  -- langue parlée : salon et langue de la carte (fr, en)
  game_version  TEXT,                        -- version du jeu de l'hôte (« 1.0.0 », « 1.8.0 »…)
  mods          TEXT NOT NULL DEFAULT '[]',  -- mods requis (liste JSON de noms de dossier)
  region        TEXT,
  players       INTEGER NOT NULL,
  max_players   INTEGER NOT NULL,
  lobby         TEXT NOT NULL DEFAULT '[]',
  message_id    TEXT,
  created_at    INTEGER NOT NULL,
  updated_at    INTEGER NOT NULL
);

-- Dernière annonce par personne : au plus une nouvelle carte toutes les 2 minutes.
CREATE TABLE IF NOT EXISTS announces (
  user_id       TEXT PRIMARY KEY,
  announced_at  INTEGER NOT NULL
);

-- Raison de sortie à montrer au joueur (« terminée », « retiré », « banni »), lue une seule fois.
CREATE TABLE IF NOT EXISTS notices (
  node_id     TEXT NOT NULL,
  network_id  TEXT NOT NULL,
  reason      TEXT NOT NULL,
  created_at  INTEGER NOT NULL,
  PRIMARY KEY (node_id, network_id)
);

-- Toutes les cartes publiées dans #parties. Le ménage (toutes les 5 minutes) supprime celles qui ne sont plus
-- liées à une partie : aucune carte ne reste orpheline. Le relais crée aussi cette table tout seul.
CREATE TABLE IF NOT EXISTS cards (
  message_ref  TEXT PRIMARY KEY,
  network_id   TEXT NOT NULL,
  created_at   INTEGER NOT NULL
);
