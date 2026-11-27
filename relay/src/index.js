// Relais MKW Online : Cloudflare Worker + D1 (offre gratuite).
//
// Rôle : connexion avec Discord (membres du serveur seulement), cartes des parties dans #parties,
// liste des parties et salon partagé pour l'outil, raison de sortie pour les joueurs.
// Les secrets (webhook, secret OAuth, clé de signature) restent dans les secrets du Worker,
// jamais dans l'outil. Aucune IP de joueur n'est stockée ni partagée.

const DISCORD_API = "https://discord.com/api/v10";
const SESSION_DAYS = 30;
const ANNOUNCE_GAP_MS = 2 * 60 * 1000;   // au plus une nouvelle carte toutes les 2 minutes par personne (les mises à jour ne comptent pas)
const STALE_MS = 10 * 60 * 1000;         // partie sans nouvelles de l'hôte depuis 10 minutes : retirée
const ORPHAN_GRACE_MS = 2 * 60 * 1000;   // carte publiée sans partie liée depuis 2 minutes : supprimée par le ménage
const MAX_BODY = 16 * 1024;
const MODES = ["50cc", "100cc", "150cc"];
// Le 200cc n'est plus un mode mais un mod (outil v0.2.14). Un ancien outil qui envoie « 200cc » ou « 200cc · mod »
// donne une partie en 150cc avec le mod « 200cc » requis.
const OLD_200CC = ["200cc", "200cc · mod"];
// Langue parlée dans la partie : décide du salon (webhook) et de la langue de la carte.
const LANGS = ["fr", "en"];
const REASONS = ["ended", "removed", "banned"];
const STATES = ["host", "accepted", "pending"];
const RE_NET = /^[0-9a-f]{16}$/;
const RE_NODE = /^[0-9a-f]{10}$/;
const RE_STATE = /^[A-Za-z0-9_-]{16,64}$/;
const RE_VERSION = /^\d{1,3}\.\d{1,3}\.\d{1,3}$/;
// Nom de mod : nom du dossier dans game\mods (lettres, chiffres, espace, . _ -), 6 mods au plus.
const RE_MOD = /^[\p{L}\p{N} ._-]{1,32}$/u;
const MAX_MODS = 6;

export default {
  async fetch(request, env) {
    try {
      return await route(request, env);
    } catch (e) {
      if (e instanceof HttpError) return json({ error: e.message, ...e.extra }, e.status);
      console.error(e);
      return json({ error: "Erreur interne du relais." }, 500);
    }
  },
  async scheduled(_event, env, ctx) {
    ctx.waitUntil(cleanup(env));
  },
};

class HttpError extends Error {
  constructor(status, message, extra = {}) {
    super(message);
    this.status = status;
    this.extra = extra; // champs en plus dans la réponse (ex. retryAfter en secondes)
  }
}

async function route(request, env) {
  const url = new URL(request.url);
  const path = url.pathname.replace(/\/+$/, "") || "/";
  const m = request.method;
  let p;

  // Pages publiques
  if (m === "GET" && path === "/") return text("Relais MKW Online.");
  if (m === "GET" && path === "/auth/start") return authStart(url, env);
  if (m === "GET" && path === "/auth/callback") return authCallback(url, env);
  if (m === "GET" && (p = path.match(/^\/join\/([0-9a-f]{16})$/))) return joinPage(p[1], env);

  // API de l'outil : connexion Discord obligatoire
  const me = await requireSession(request, env);
  if (m === "GET" && path === "/api/me") return json(publicUser(me));
  if (m === "POST" && path === "/api/me/node") return linkNode(request, env, me);
  if (m === "GET" && path === "/api/me/notices") return readNotices(url, env, me);
  if (m === "GET" && path === "/api/parties") return listParties(env);
  if (m === "POST" && path === "/api/parties") return upsertParty(request, env, me);
  if (m === "DELETE" && (p = path.match(/^\/api\/parties\/([0-9a-f]{16})$/))) return endParty(p[1], env, me);
  if (m === "GET" && (p = path.match(/^\/api\/parties\/([0-9a-f]{16})\/lobby$/))) return lobby(p[1], env);
  if (m === "POST" && (p = path.match(/^\/api\/parties\/([0-9a-f]{16})\/notices$/))) return postNotice(p[1], request, env, me);
  if (m === "GET" && (p = path.match(/^\/api\/nodes\/([0-9a-f]{10})$/))) return nodeInfo(p[1], env);
  throw new HttpError(404, "Introuvable.");
}

// ---------------------------------------------------------------------------
// Connexion avec Discord (OAuth2, retour vers l'outil sur 127.0.0.1)
// ---------------------------------------------------------------------------

function authStart(url, env) {
  const port = Number(url.searchParams.get("port"));
  const state = url.searchParams.get("state") ?? "";
  if (!Number.isInteger(port) || port < 1024 || port > 65535) throw new HttpError(400, "Port invalide.");
  if (!RE_STATE.test(state)) throw new HttpError(400, "Paramètre state invalide.");
  return signState(env, { port, state, exp: Date.now() + 10 * 60 * 1000 }).then((signed) => {
    const auth = new URL("https://discord.com/oauth2/authorize");
    auth.searchParams.set("client_id", env.DISCORD_CLIENT_ID);
    auth.searchParams.set("response_type", "code");
    auth.searchParams.set("redirect_uri", `${url.origin}/auth/callback`);
    auth.searchParams.set("scope", "identify guilds.members.read");
    auth.searchParams.set("state", signed);
    return Response.redirect(auth.toString(), 302);
  });
}

async function authCallback(url, env) {
  const flow = await verifyState(env, url.searchParams.get("state") ?? "");
  const back = (params) => {
    const target = new URL(`http://127.0.0.1:${flow.port}/callback`);
    target.searchParams.set("state", flow.state);
    for (const [k, v] of Object.entries(params)) target.searchParams.set(k, v);
    return Response.redirect(target.toString(), 302);
  };
  const code = url.searchParams.get("code");
  if (!code) return back({ error: "denied" });

  const tokenRes = await fetch(`${DISCORD_API}/oauth2/token`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({
      grant_type: "authorization_code",
      code,
      redirect_uri: `${url.origin}/auth/callback`,
      client_id: env.DISCORD_CLIENT_ID,
      client_secret: env.DISCORD_CLIENT_SECRET,
    }),
  });
  if (!tokenRes.ok) return back({ error: "discord" });
  const { access_token } = await tokenRes.json();
  const headers = { Authorization: `Bearer ${access_token}` };

  const userRes = await fetch(`${DISCORD_API}/users/@me`, { headers });
  if (!userRes.ok) return back({ error: "discord" });
  const user = await userRes.json();

  // Membre du serveur ? Un banni n'est plus membre : il est refusé ici.
  const memberRes = await fetch(`${DISCORD_API}/users/@me/guilds/${env.GUILD_ID}/member`, { headers });
  if (memberRes.status === 404 || memberRes.status === 403) return back({ error: "not_member" });
  if (!memberRes.ok) return back({ error: "discord" });
  const member = await memberRes.json();

  const username = clean(member.nick || user.global_name || user.username, 32) || "Joueur";
  const token = randomToken();
  const now = Date.now();
  await env.DB.prepare(
    "INSERT INTO sessions (token_hash, user_id, username, avatar, created_at, expires_at) VALUES (?, ?, ?, ?, ?, ?)"
  ).bind(await sha256(token), user.id, username, user.avatar ?? null, now, now + SESSION_DAYS * 86400000).run();
  return back({ token });
}

async function requireSession(request, env) {
  const header = request.headers.get("Authorization") ?? "";
  const token = header.startsWith("Bearer ") ? header.slice(7).trim() : "";
  if (token.length < 20 || token.length > 100) throw new HttpError(401, "Connecte-toi avec Discord.");
  const row = await env.DB.prepare("SELECT * FROM sessions WHERE token_hash = ? AND expires_at > ?")
    .bind(await sha256(token), Date.now()).first();
  if (!row) throw new HttpError(401, "Connexion expirée : reconnecte-toi avec Discord.");
  return row;
}

// ---------------------------------------------------------------------------
// Lien compte Discord <-> PC, raisons de sortie
// ---------------------------------------------------------------------------

async function linkNode(request, env, me) {
  const { nodeId } = await body(request);
  if (!RE_NODE.test(nodeId ?? "")) throw new HttpError(400, "Node ID invalide.");
  // Le dernier compte qui déclare ce PC l'emporte : le nom affiché à l'hôte est indicatif,
  // l'hôte accepte toujours lui-même (jamais d'acceptation automatique).
  await env.DB.prepare(
    "INSERT INTO nodes (node_id, user_id, username, avatar, updated_at) VALUES (?, ?, ?, ?, ?) " +
    "ON CONFLICT(node_id) DO UPDATE SET user_id = excluded.user_id, username = excluded.username, avatar = excluded.avatar, updated_at = excluded.updated_at"
  ).bind(nodeId, me.user_id, me.username, me.avatar, Date.now()).run();
  return json({ ok: true });
}

async function nodeInfo(nodeId, env) {
  const row = await env.DB.prepare("SELECT user_id, username, avatar FROM nodes WHERE node_id = ?").bind(nodeId).first();
  return json(row ? { nodeId, username: row.username, avatar: avatarUrl(row.user_id, row.avatar) } : { nodeId, username: null, avatar: null });
}

async function postNotice(networkId, request, env, me) {
  const party = await ownParty(networkId, env, me);
  const { nodeId, reason } = await body(request);
  if (!RE_NODE.test(nodeId ?? "")) throw new HttpError(400, "Node ID invalide.");
  if (!REASONS.includes(reason)) throw new HttpError(400, "Raison invalide.");
  await env.DB.prepare(
    "INSERT INTO notices (node_id, network_id, reason, created_at) VALUES (?, ?, ?, ?) " +
    "ON CONFLICT(node_id, network_id) DO UPDATE SET reason = excluded.reason, created_at = excluded.created_at"
  ).bind(nodeId, party.network_id, reason, Date.now()).run();
  return json({ ok: true });
}

/** Le joueur lit (une seule fois) pourquoi il a perdu l'accès, seulement pour ses propres PC. */
async function readNotices(url, env, me) {
  const networkId = url.searchParams.get("networkId") ?? "";
  if (!RE_NET.test(networkId)) throw new HttpError(400, "Code de partie invalide.");
  const rows = (await env.DB.prepare(
    "SELECT n.node_id, n.reason FROM notices n JOIN nodes d ON d.node_id = n.node_id WHERE d.user_id = ? AND n.network_id = ?"
  ).bind(me.user_id, networkId).all()).results;
  for (const r of rows) {
    await env.DB.prepare("DELETE FROM notices WHERE node_id = ? AND network_id = ?").bind(r.node_id, networkId).run();
  }
  return json(rows.map((r) => ({ nodeId: r.node_id, reason: r.reason })));
}

// ---------------------------------------------------------------------------
// Parties : liste, carte Discord, salon partagé
// ---------------------------------------------------------------------------

async function listParties(env) {
  const rows = (await env.DB.prepare("SELECT * FROM parties ORDER BY created_at DESC LIMIT 50").all()).results;
  return json(rows.map(publicParty));
}

async function lobby(networkId, env) {
  const row = await env.DB.prepare("SELECT * FROM parties WHERE network_id = ?").bind(networkId).first();
  if (!row) throw new HttpError(404, "Partie terminée.");
  return json({ ...publicParty(row), lobby: JSON.parse(row.lobby) });
}

async function upsertParty(request, env, me) {
  const input = await body(request);
  const networkId = input.networkId ?? "";
  if (!RE_NET.test(networkId)) throw new HttpError(400, "Code de partie invalide.");
  const name = clean(input.name, 60);
  if (!name) throw new HttpError(400, "Donne un nom à la partie.");
  const old200 = OLD_200CC.includes(input.mode);
  const mode = MODES.includes(input.mode) ? input.mode : "150cc";
  const lang = LANGS.includes(input.lang) ? input.lang : "fr"; // outil d'avant la v0.2.7 : français
  // Version du jeu de l'hôte (« 1.0.0 », « 1.8.0 »…) : en LAN, seules les mêmes versions se voient.
  const gameVersion = typeof input.gameVersion === "string" && RE_VERSION.test(input.gameVersion) ? input.gameVersion : null;
  // Mods requis par la partie : tous les joueurs doivent les avoir.
  const mods = Array.isArray(input.mods)
    ? [...new Set(input.mods.filter((m) => typeof m === "string" && RE_MOD.test(m) && m.trim() === m))].slice(0, MAX_MODS)
    : [];
  if (old200 && !mods.includes("200cc")) mods.unshift("200cc");
  if (mods.length > MAX_MODS) mods.length = MAX_MODS;
  const modsJson = JSON.stringify(mods);
  await ensureLangColumn(env);
  const max = Number(env.MAX_PLAYERS) || 10;
  const lobbyList = await buildLobby(input.lobby, env, me);
  const players = Math.min(max, lobbyList.filter((p) => p.state !== "pending").length || 1);
  const now = Date.now();

  const existing = await env.DB.prepare("SELECT * FROM parties WHERE host_user_id = ?").bind(me.user_id).first();
  if (existing && existing.network_id !== networkId) {
    throw new HttpError(409, "Tu as déjà une partie ouverte : termine-la d'abord.");
  }
  const taken = await env.DB.prepare("SELECT host_user_id FROM parties WHERE network_id = ?").bind(networkId).first();
  if (taken && taken.host_user_id !== me.user_id) throw new HttpError(403, "Cette partie appartient à un autre hôte.");

  const party = {
    network_id: networkId, host_user_id: me.user_id, host_name: me.username, host_avatar: me.avatar,
    name, mode, lang, game_version: gameVersion, mods, players, max_players: max, region: countryOf(request) ?? existing?.region ?? null,
    lobby: lobbyList, created_at: existing?.created_at ?? now,
  };

  if (!existing) {
    const last = await env.DB.prepare("SELECT announced_at FROM announces WHERE user_id = ?").bind(me.user_id).first();
    if (last && now - last.announced_at < ANNOUNCE_GAP_MS) {
      const left = ANNOUNCE_GAP_MS - (now - last.announced_at);
      throw new HttpError(429, `Une annonce toutes les ${ANNOUNCE_GAP_MS / 60000} minutes au plus : réessaie dans ${Math.ceil(left / 60000)} min.`,
        { retryAfter: Math.ceil(left / 1000) });
    }
    // On réserve la partie AVANT de publier : si deux demandes arrivent en même temps, une seule
    // réussit l'insertion et publie la carte (sinon : deux cartes dans #parties).
    const claim = await env.DB.prepare(
      "INSERT INTO parties (network_id, host_user_id, host_name, host_avatar, name, mode, lang, game_version, mods, region, players, max_players, lobby, message_id, created_at, updated_at) " +
      "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL, ?, ?) ON CONFLICT DO NOTHING"
    ).bind(networkId, me.user_id, me.username, me.avatar, name, mode, lang, gameVersion, modsJson, party.region, players, max, JSON.stringify(lobbyList), now, now).run();
    if (!claim.meta?.changes) return json({ ok: true }); // l'autre demande s'en occupe
    let messageId;
    try {
      messageId = await postCard(env, party);
    } catch (e) {
      await env.DB.prepare("DELETE FROM parties WHERE network_id = ? AND message_id IS NULL").bind(networkId).run();
      throw e;
    }
    await env.DB.prepare("UPDATE parties SET message_id = ? WHERE network_id = ?").bind(messageId, networkId).run();
    await env.DB.prepare(
      "INSERT INTO announces (user_id, announced_at) VALUES (?, ?) ON CONFLICT(user_id) DO UPDATE SET announced_at = excluded.announced_at"
    ).bind(me.user_id, now).run();
  } else {
    let messageId = existing.message_id;
    if (messageId && (existing.lang ?? "fr") !== lang) {
      // Langue changée : la carte change de salon. La nouvelle est publiée d'abord (si Discord la refuse,
      // l'ancienne reste), puis l'ancienne est retirée. Ce n'est pas une nouvelle annonce : pas d'attente.
      messageId = await postCard(env, party);
      await deleteCard(env, existing.message_id);
    } else if (messageId) {
      // On ne retouche la carte Discord que si ce qu'elle affiche a changé (limites de Discord).
      const cardChanged = existing.name !== name || existing.mode !== mode || existing.players !== players
        || (existing.game_version ?? null) !== gameVersion || (existing.mods ?? "[]") !== modsJson;
      if (cardChanged) await editCard(env, messageId, party);
    }
    await env.DB.prepare(
      "UPDATE parties SET name = ?, mode = ?, lang = ?, game_version = ?, mods = ?, players = ?, lobby = ?, host_name = ?, host_avatar = ?, message_id = ?, updated_at = ? WHERE network_id = ?"
    ).bind(name, mode, lang, gameVersion, modsJson, players, JSON.stringify(lobbyList), me.username, me.avatar, messageId, now, networkId).run();
  }
  return json({ ok: true });
}

async function endParty(networkId, env, me) {
  const party = await ownParty(networkId, env, me);
  await removeParty(env, party);
  return json({ ok: true });
}

async function ownParty(networkId, env, me) {
  const row = await env.DB.prepare("SELECT * FROM parties WHERE network_id = ?").bind(networkId).first();
  if (!row) throw new HttpError(404, "Partie introuvable.");
  if (row.host_user_id !== me.user_id) throw new HttpError(403, "Seul l'hôte peut faire ça.");
  return row;
}

async function removeParty(env, party) {
  if (party.message_id) await deleteCard(env, party.message_id);
  await env.DB.prepare("DELETE FROM parties WHERE network_id = ?").bind(party.network_id).run();
}

/**
 * Salon partagé : l'hôte n'envoie que des Node ID, des barres (0 à 4) et des états.
 * Les noms et avatars viennent du relais (comptes Discord liés) : l'hôte ne peut pas les inventer.
 */
async function buildLobby(list, env, me) {
  if (!Array.isArray(list)) return [];
  const out = [];
  for (const item of list.slice(0, 12)) {
    if (!RE_NODE.test(item?.nodeId ?? "") || !STATES.includes(item.state)) continue;
    const bars = Number.isInteger(item.bars) && item.bars >= 0 && item.bars <= 4 ? item.bars : 0;
    const linked = await env.DB.prepare("SELECT user_id, username, avatar FROM nodes WHERE node_id = ?").bind(item.nodeId).first();
    out.push({
      nodeId: item.nodeId,
      state: item.state,
      bars,
      name: item.state === "host" ? me.username : linked?.username ?? `Joueur-${item.nodeId.slice(-4)}`,
      avatar: item.state === "host" ? avatarUrl(me.user_id, me.avatar) : linked ? avatarUrl(linked.user_id, linked.avatar) : null,
    });
  }
  return out;
}

// ---------------------------------------------------------------------------
// Carte dans #parties (webhook, bouton-lien « Rejoindre »)
// ---------------------------------------------------------------------------

// Couleur de la barre de la carte selon le mode (gris quand la partie est pleine).
const MODE_COLORS = { "50cc": 0x2ecc71, "100cc": 0xf1c40f, "150cc": 0x3b6cf6, "200cc": 0xe74c3c, "200cc · mod": 0xe74c3c };

// Textes de la carte, dans la langue de la partie (le drapeau en tête du titre la montre tout de suite).
const CARD_TEXT = {
  fr: {
    flag: "🇫🇷", hostedBy: "Créée par", open: "Ouverte", full: "Pleine", game: "Jeu", mods: "Mods requis", country: "Pays", players: "Joueurs",
    join: "Rejoindre la partie", fullButton: "Partie pleine",
  },
  en: {
    flag: "🇬🇧", hostedBy: "Created by", open: "Open", full: "Full", game: "Game", mods: "Required mods", country: "Country", players: "Players",
    join: "Join the party", fullButton: "Party full",
  },
};

function textFor(lang) {
  return CARD_TEXT[lang] ?? CARD_TEXT.fr;
}

/** Ce que montrent les deux formats de carte. */
function cardData(env, party) {
  const t = textFor(party.lang);
  // « Mode : » en français (espace avant les deux-points), « Mode: » en anglais.
  const label = (text) => (party.lang === "en" ? `${text}:` : `${text} :`);
  const full = party.players >= party.max_players;
  const bar = "▰".repeat(party.players) + "▱".repeat(Math.max(0, party.max_players - party.players));
  return {
    full,
    title: `🏁 ${md(party.name)}`, // la langue se voit au salon et au texte : pas de drapeau en double avec le pays
    hostedBy: `${t.hostedBy} ${md(party.host_name)}`,
    avatar: avatarUrl(party.host_user_id, party.host_avatar, 256),
    color: full ? 0x8a8f98 : MODE_COLORS[party.mode] ?? 0x3b6cf6,
    status: full ? `🔴 **${t.full}**` : `🟢 **${t.open}**`,
    infos: [`**${label("Mode")}** ${party.mode}`, ...(party.game_version ? [`**${label(t.game)}** ${party.game_version}`] : []),
      ...(party.region ? [`**${label(t.country)}** ${countryLabel(party.region, party.lang)}`] : [])].join("   ·   "),
    modsLine: party.mods?.length ? `🧩 **${label(t.mods)}** ${party.mods.map(md).join(", ")}` : "",
    players: `👥 **${label(t.players)}**  \`${bar}\`  **${party.players}/${party.max_players}**`,
    button: {
      type: 2, style: 5, url: `${env.PUBLIC_URL}/join/${party.network_id}`, disabled: full,
      label: full ? t.fullButton : t.join, emoji: { name: full ? "🔒" : "🎮" },
    },
  };
}

/**
 * Nouveau format de Discord (« Components V2 ») : grand titre et avatar de l'hôte en grand à droite,
 * séparateur, joueurs en bas, bouton dans la carte. Ce format ne permet une image qu'à droite.
 */
function cardV2(env, party) {
  const d = cardData(env, party);
  return {
    flags: 1 << 15, // IS_COMPONENTS_V2
    allowed_mentions: { parse: [] }, // jamais de @everyone, ni aucune mention
    components: [{
      type: 17, // conteneur, barre de couleur à gauche
      accent_color: d.color,
      components: [
        {
          type: 9, // section : texte + avatar à droite
          components: [
            { type: 10, content: `# ${d.title}` },
            { type: 10, content: `### ${d.hostedBy}` },
            // Une ligne vide entre chaque info : la carte respire.
            { type: 10, content: [d.status, d.infos, d.modsLine].filter(Boolean).join("\n\n") },
          ],
          accessory: { type: 11, media: { url: d.avatar } },
        },
        { type: 14, divider: true, spacing: 2 }, // grand espace avant les joueurs
        { type: 10, content: d.players },
        { type: 1, components: [d.button] },
      ],
    }],
  };
}

/** Format classique (secours si Discord refuse le nouveau format avec ce webhook). */
function cardClassic(env, party) {
  const d = cardData(env, party);
  return {
    allowed_mentions: { parse: [] },
    embeds: [{
      author: { name: `${textFor(party.lang).hostedBy} ${party.host_name}`, icon_url: avatarUrl(party.host_user_id, party.host_avatar) },
      title: d.title,
      description: [d.status, d.infos, d.modsLine, d.players].filter(Boolean).join("\n\n"),
      color: d.color,
      thumbnail: { url: d.avatar },
    }],
    components: [{ type: 1, components: [d.button] }],
  };
}

/** Liste de mods enregistrée en JSON dans la base (vide si absente ou illisible). */
function parseMods(text) {
  try {
    const list = JSON.parse(text ?? "[]");
    return Array.isArray(list) ? list.filter((m) => typeof m === "string" && RE_MOD.test(m)).slice(0, MAX_MODS) : [];
  } catch {
    return [];
  }
}

/** Pseudo sans mise en forme Discord (gras, barré, liens…). */
function md(text) {
  return String(text ?? "")
    .replace(/([\\*_~`|>\[\]()#<])/g, "\\$1")
    // Jamais de lien cliquable dans une carte publiée par le serveur (hameçonnage) : Discord rend cliquables
    // « https://… » et les invitations « discord.gg/… ». Un espace invisible casse le lien, le texte reste lisible.
    .replace(/:\/\//g, ":​//")
    .replace(/\b(discord(?:app)?)\.(gg|com\/invite|io|me|li)\b/gi, "$1​.$2");
}

// L'ID de message garde le salon et le format de la carte : « en:v2:123… » = salon anglais, nouveau format ;
// « v2:123… » ou « 123… » (sans langue) = salon principal (français). Un message reste dans son salon et garde son format.

/**
 * Salon de la langue : DISCORD_WEBHOOK_URL_FR (français) et DISCORD_WEBHOOK_URL_EN (anglais, facultatif :
 * sans lui, le salon français). DISCORD_WEBHOOK_URL est l'ancien nom du salon français, lu en secours.
 */
function webhookFor(env, lang) {
  const fr = env.DISCORD_WEBHOOK_URL_FR || env.DISCORD_WEBHOOK_URL;
  return lang === "en" && env.DISCORD_WEBHOOK_URL_EN ? env.DISCORD_WEBHOOK_URL_EN : fr;
}

function parseRef(messageRef) {
  let rest = messageRef;
  let lang = "fr";
  if (rest.startsWith("en:")) { lang = "en"; rest = rest.slice(3); }
  const v2 = rest.startsWith("v2:");
  return { lang, v2, id: v2 ? rest.slice(3) : rest };
}

async function sendCard(env, lang, method, path, body) {
  return fetch(`${webhookFor(env, lang)}${path}`, {
    method, headers: { "Content-Type": "application/json" }, body: JSON.stringify(body),
  });
}

async function postCard(env, party) {
  // Sans webhook anglais configuré, la carte (en anglais) part dans le salon principal : notée « fr » pour la retrouver.
  const lang = party.lang === "en" && env.DISCORD_WEBHOOK_URL_EN ? "en" : "fr";
  const prefix = lang === "en" ? "en:" : "";
  const v2 = await sendCard(env, lang, "POST", "?wait=true&with_components=true", cardV2(env, party));
  if (v2.ok) {
    const ref = `${prefix}v2:${(await v2.json()).id}`;
    await rememberCard(env, ref, party.network_id);
    return ref;
  }
  console.warn("Nouveau format refusé par Discord, carte classique :", v2.status, await v2.text());
  const classic = await sendCard(env, lang, "POST", "?wait=true&with_components=true", cardClassic(env, party));
  if (!classic.ok) throw new HttpError(502, "Discord refuse la carte de la partie. Réessaie dans un instant.");
  const ref = `${prefix}${(await classic.json()).id}`;
  await rememberCard(env, ref, party.network_id);
  return ref;
}

async function editCard(env, messageRef, party) {
  const ref = parseRef(messageRef);
  await sendCard(env, ref.lang, "PATCH", `/messages/${ref.id}?with_components=true`, ref.v2 ? cardV2(env, party) : cardClassic(env, party));
}

async function deleteCard(env, messageRef) {
  const ref = parseRef(messageRef);
  const res = await fetch(`${webhookFor(env, ref.lang)}/messages/${ref.id}`, { method: "DELETE" });
  if (res.ok || res.status === 404) {
    await ensureCards(env);
    await env.DB.prepare("DELETE FROM cards WHERE message_ref = ?").bind(messageRef).run();
  }
}

/**
 * Registre de TOUTES les cartes publiées dans #parties. Le ménage supprime celles qui ne sont plus liées
 * à une partie (carte en double, plantage au mauvais moment…) : aucune carte ne peut rester orpheline.
 * La table se crée toute seule (rien à faire dans la base D1).
 */
let cardsReady = false;
async function ensureCards(env) {
  if (cardsReady) return;
  await env.DB.prepare("CREATE TABLE IF NOT EXISTS cards (message_ref TEXT PRIMARY KEY, network_id TEXT NOT NULL, created_at INTEGER NOT NULL)").run();
  cardsReady = true;
}

/**
 * Colonnes ajoutées après la première version (« lang » en v0.2.7, « game_version » en v0.2.8) :
 * créées toutes seules, rien à faire dans la base D1.
 */
let columnsReady = false;
async function ensureLangColumn(env) {
  if (columnsReady) return;
  for (const sql of [
    "ALTER TABLE parties ADD COLUMN lang TEXT NOT NULL DEFAULT 'fr'",
    "ALTER TABLE parties ADD COLUMN game_version TEXT",
    "ALTER TABLE parties ADD COLUMN mods TEXT NOT NULL DEFAULT '[]'",
  ]) {
    try {
      await env.DB.prepare(sql).run();
    } catch (e) {
      if (!/duplicate column/i.test(String(e?.message ?? e))) throw e; // déjà là : normal
    }
  }
  columnsReady = true;
}

async function rememberCard(env, messageRef, networkId) {
  await ensureCards(env);
  await env.DB.prepare("INSERT OR REPLACE INTO cards (message_ref, network_id, created_at) VALUES (?, ?, ?)").bind(messageRef, networkId, Date.now()).run();
}

// ---------------------------------------------------------------------------
// Page du bouton « Rejoindre » : ouvre l'outil (mkwlan://join/<code>)
// ---------------------------------------------------------------------------

async function joinPage(networkId, env) {
  await ensureLangColumn(env);
  const row = await env.DB.prepare("SELECT name, host_name, lang FROM parties WHERE network_id = ?").bind(networkId).first();
  const en = row?.lang === "en";
  const t = en
    ? { host: "host", ended: "Party ended", page: "Join", opening: "MKW Online is opening. If not, click the button.", open: "Open MKW Online",
        noTool: "No tool yet? Download it from the #download-the-tool channel of the Discord server.", closed: "This party is no longer open." }
    : { host: "hôte", ended: "Partie terminée", page: "Rejoindre", opening: "L'outil MKW Online va s'ouvrir. Sinon, clique sur le bouton.", open: "Ouvrir MKW Online",
        noTool: "Pas encore l'outil ? Télécharge-le dans le salon #télécharger-l-outil du serveur Discord.", closed: "Cette partie n'est plus ouverte." };
  const title = row ? `${escapeHtml(row.name)} · ${t.host} ${escapeHtml(row.host_name)}` : t.ended;
  const app = `mkwlan://join/${networkId}`;
  return html(`<!doctype html><html lang="${en ? "en" : "fr"}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>${t.page} · MKW Online</title>
<style>body{font-family:system-ui,sans-serif;background:#0f1115;color:#e8eaed;display:grid;place-items:center;min-height:100vh;margin:0}
main{max-width:420px;text-align:center;padding:32px}a.b{display:inline-block;margin-top:18px;padding:12px 22px;border-radius:12px;background:#3b6cf6;color:#fff;text-decoration:none;font-weight:600}
p{color:#9aa0a6}</style></head><body><main><h1>${title}</h1>
${row ? `<p>${t.opening}</p><a class="b" href="${app}">${t.open}</a>
<p>${t.noTool}</p>
<script>setTimeout(function(){location.href=${JSON.stringify(app)}},400)</script>` : `<p>${t.closed}</p>`}
</main></body></html>`);
}

// ---------------------------------------------------------------------------
// Ménage automatique (toutes les 5 minutes)
// ---------------------------------------------------------------------------

async function cleanup(env) {
  const now = Date.now();
  const stale = (await env.DB.prepare("SELECT * FROM parties WHERE updated_at < ?").bind(now - STALE_MS).all()).results;
  for (const party of stale) await removeParty(env, party);
  // Cartes qui ne correspondent plus à une partie en cours (après 2 minutes, le temps qu'une publication se termine).
  await ensureCards(env);
  const orphans = (await env.DB.prepare(
    "SELECT c.message_ref FROM cards c LEFT JOIN parties p ON p.message_id = c.message_ref WHERE p.network_id IS NULL AND c.created_at < ?"
  ).bind(now - ORPHAN_GRACE_MS).all()).results;
  for (const card of orphans) await deleteCard(env, card.message_ref);
  await env.DB.prepare("DELETE FROM sessions WHERE expires_at < ?").bind(now).run();
  await env.DB.prepare("DELETE FROM notices WHERE created_at < ?").bind(now - 86400000).run();
}

// ---------------------------------------------------------------------------
// Outils
// ---------------------------------------------------------------------------

function publicUser(me) {
  return { id: me.user_id, username: me.username, avatar: avatarUrl(me.user_id, me.avatar) };
}

function publicParty(r) {
  return {
    networkId: r.network_id, name: r.name, mode: r.mode, lang: r.lang ?? "fr", gameVersion: r.game_version ?? null, mods: parseMods(r.mods), region: countryName(r.region, "fr"),
    players: r.players, maxPlayers: r.max_players,
    host: { name: r.host_name, avatar: avatarUrl(r.host_user_id, r.host_avatar) },
  };
}

/**
 * Pays de l'hôte (code à 2 lettres donné par Cloudflare, « FR »), jamais la région, la ville ni l'IP.
 * Rangé dans la colonne « region » (les anciennes parties y avaient une région, affichée telle quelle).
 */
function countryOf(request) {
  const code = request.cf?.country;
  return typeof code === "string" && /^[A-Z]{2}$/.test(code) ? code : null;
}

/** Drapeau du pays : deux « lettres régionales » Unicode (FR → 🇫🇷). */
function countryFlag(code) {
  return String.fromCodePoint(...[...code].map((ch) => 0x1f1e6 + ch.charCodeAt(0) - 65));
}

/** Nom du pays dans la langue voulue (France, Germany…) ; le code si la langue n'est pas connue. */
function countryName(code, lang) {
  if (!code) return null;
  if (!/^[A-Z]{2}$/.test(code)) return clean(code, 40); // ancienne partie : la région d'avant
  try {
    return new Intl.DisplayNames([lang === "en" ? "en" : "fr"], { type: "region" }).of(code) ?? code;
  } catch {
    return code;
  }
}

/** « 🇫🇷 France » pour la carte (ou l'ancienne région telle quelle). */
function countryLabel(code, lang) {
  if (!/^[A-Z]{2}$/.test(code ?? "")) return md(code);
  return `${countryFlag(code)} ${md(countryName(code, lang))}`;
}

function avatarUrl(userId, hash, size = 128) {
  if (hash && /^(a_)?[0-9a-f]{32}$/.test(hash)) return `https://cdn.discordapp.com/avatars/${userId}/${hash}.png?size=${size}`;
  try {
    return `https://cdn.discordapp.com/embed/avatars/${Number((BigInt(userId) >> 22n) % 6n)}.png`;
  } catch {
    return "https://cdn.discordapp.com/embed/avatars/0.png";
  }
}

/** Texte propre : sans caractères de contrôle, espaces réduits, longueur limitée. */
function clean(value, max) {
  if (typeof value !== "string") return "";
  return value.replace(/[\u0000-\u001f\u007f-\u009f\u200b-\u200f\u2028-\u202e]/g, " ").replace(/\s+/g, " ").trim().slice(0, max);
}

function escapeHtml(s) {
  return String(s).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
}

async function body(request) {
  const length = Number(request.headers.get("Content-Length") ?? 0);
  if (length > MAX_BODY) throw new HttpError(413, "Requête trop grosse.");
  const raw = await request.text();
  if (raw.length > MAX_BODY) throw new HttpError(413, "Requête trop grosse.");
  try {
    const parsed = JSON.parse(raw);
    if (parsed && typeof parsed === "object") return parsed;
  } catch { /* plus bas */ }
  throw new HttpError(400, "JSON invalide.");
}

function json(data, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store" } });
}

function text(s) {
  return new Response(s, { headers: { "Content-Type": "text/plain; charset=utf-8" } });
}

function html(s) {
  return new Response(s, {
    headers: {
      "Content-Type": "text/html; charset=utf-8",
      "Content-Security-Policy": "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'",
      "X-Frame-Options": "DENY",
    },
  });
}

function randomToken() {
  const bytes = crypto.getRandomValues(new Uint8Array(32));
  return base64url(bytes);
}

function base64url(bytes) {
  let s = "";
  for (const b of bytes) s += String.fromCharCode(b);
  return btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function fromBase64url(s) {
  const b64 = s.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(s.length / 4) * 4, "=");
  return Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
}

async function sha256(value) {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(value));
  return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

async function hmacKey(env) {
  return crypto.subtle.importKey("raw", new TextEncoder().encode(env.STATE_SECRET), { name: "HMAC", hash: "SHA-256" }, false, ["sign", "verify"]);
}

/** « state » OAuth signé : le relais seul peut le fabriquer, et il expire au bout de 10 minutes. */
async function signState(env, payload) {
  const data = base64url(new TextEncoder().encode(JSON.stringify(payload)));
  const sig = await crypto.subtle.sign("HMAC", await hmacKey(env), new TextEncoder().encode(data));
  return `${data}.${base64url(new Uint8Array(sig))}`;
}

async function verifyState(env, signed) {
  const [data, sig] = signed.split(".");
  if (!data || !sig) throw new HttpError(400, "Connexion invalide : recommence depuis l'outil.");
  let ok = false;
  let payload = null;
  try {
    ok = await crypto.subtle.verify("HMAC", await hmacKey(env), fromBase64url(sig), new TextEncoder().encode(data));
    if (ok) payload = JSON.parse(new TextDecoder().decode(fromBase64url(data)));
  } catch { ok = false; }
  if (!ok) throw new HttpError(400, "Connexion invalide : recommence depuis l'outil.");
  if (!payload || payload.exp < Date.now() || !RE_STATE.test(payload.state ?? "")) {
    throw new HttpError(400, "Connexion expirée : recommence depuis l'outil.");
  }
  return payload;
}
