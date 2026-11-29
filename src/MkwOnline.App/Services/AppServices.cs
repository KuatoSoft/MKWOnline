using System.IO;
using System.Net;
using MkwOnline.Core;
using MkwOnline.Core.Game;
using MkwOnline.Core.Hosting;
using MkwOnline.Core.Relay;
using MkwOnline.Core.Networking;
using MkwOnline.Core.Security;
using MkwOnline.Core.Storage;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.App.Services;

/// <summary>
/// État partagé par tous les écrans : réglages, liste noire, ZeroTier (local et compte de l'hôte)
/// et lancement du jeu. Les écrans ne parlent qu'à cette classe, jamais directement entre eux.
/// </summary>
public sealed class AppServices : IDisposable
{
    private ZeroTierLocal? _local;

    public AppSettings Settings { get; } = AppSettings.Load();
    public BanList Bans { get; } = new();

    /// <summary>Demandes pour rejoindre la partie de l'hôte (son et pastille, une seule fois par vraie demande).</summary>
    public JoinWatch Joins { get; } = new();

    /// <summary>API ZeroTier Central de l'hôte. Null tant qu'aucun token n'est enregistré.</summary>
    public ZeroTierCentral? Central { get; private set; }

    /// <summary>Node ID ZeroTier de ce PC (connu après le premier état ZeroTier lu).</summary>
    public string? NodeId => LastStatus?.NodeId;

    public ZtStatus? LastStatus { get; private set; }
    public string? StatusError { get; private set; }

    /// <summary>Message à afficher dans la barre d'état (texte, est-ce une erreur).</summary>
    public event Action<string, bool>? MessagePosted;

    /// <summary>L'état de ZeroTier ou du jeu a changé.</summary>
    public event Action? StatusChanged;

    /// <summary>
    /// Service ZeroTier de ce PC. Créé à la demande, pour réessayer si ZeroTier
    /// n'était pas encore prêt au démarrage de l'outil.
    /// </summary>
    public ZeroTierLocal Local => _local ??= new ZeroTierLocal();

    public GameInstall? Game => GameInstall.FromFolder(Settings.GameFolder);

    private (string? Folder, DateTime At, GameVersion? Value) _gameVersion;

    /// <summary>Version du jeu de ce PC (relue au plus une fois par minute, ou quand le dossier du jeu change).</summary>
    public GameVersion? GameVersion
    {
        get
        {
            var now = DateTime.UtcNow;
            if (_gameVersion.Folder != Settings.GameFolder || now - _gameVersion.At > TimeSpan.FromMinutes(1))
                _gameVersion = (Settings.GameFolder, now, Game?.ReadVersion());
            return _gameVersion.Value;
        }
    }

    public void Post(string text, bool isError = false)
    {
        Journal.Write((isError ? "ERREUR affichée : " : "Message affiché : ") + text);
        MessagePosted?.Invoke(text, isError);
    }

    /// <summary>Demande d'ouvrir l'assistant du premier lancement (bouton dans Réglages).</summary>
    public event Action? SetupRequested;
    public void RequestSetup() => SetupRequested?.Invoke();

    public void SaveSettings()
    {
        Settings.Save();
        StatusChanged?.Invoke();
    }

    public async Task RefreshStatusAsync()
    {
        try
        {
            LastStatus = await Local.GetStatusAsync();
            StatusError = null;
        }
        catch (ZeroTierException e)
        {
            LastStatus = null;
            StatusError = e.Message;
            _local?.Dispose();
            _local = null;
        }
        StatusChanged?.Invoke();
    }

    // ----- Token ZeroTier de l'hôte (coffre de Windows) -----

    public void LoadCentralFromVault()
    {
        var token = SecretStore.Read(SecretStore.ZeroTierTokenTarget);
        Central = string.IsNullOrWhiteSpace(token) ? null : new ZeroTierCentral(token);
    }

    /// <summary>Vérifie le token auprès de ZeroTier, puis le range chiffré dans le coffre de Windows.</summary>
    public async Task SaveCentralKeyAsync(string token)
    {
        if (ZeroTierCentral.CheckKeyShape(token) is { } problem) throw new ArgumentException(problem);
        var central = new ZeroTierCentral(token);
        try
        {
            await central.ListNetworksAsync();
        }
        catch
        {
            central.Dispose();
            throw;
        }
        SecretStore.Save(SecretStore.ZeroTierTokenTarget, token.Trim());
        Central?.Dispose();
        Central = central;
    }

    public void DeleteCentralKey()
    {
        SecretStore.Delete(SecretStore.ZeroTierTokenTarget);
        Central?.Dispose();
        Central = null;
    }

    // ----- Connexions aux parties (seulement celles ouvertes par l'outil) -----

    public async Task JoinPartyAsync(string networkId)
    {
        Journal.Write($"Rejoint la partie {networkId}.");
        await Local.JoinAsync(networkId);
        Track(networkId, open: true);
    }

    public async Task LeavePartyAsync(string networkId)
    {
        Journal.Write($"Quitte la partie {networkId}.");
        try { await Local.LeaveAsync(networkId); }
        catch (ZeroTierException) { /* déjà quittée */ }
        Track(networkId, open: false);
    }

    private void Track(string networkId, bool open)
    {
        Settings.OpenParties.RemoveAll(id => id == networkId);
        if (open) Settings.OpenParties.Add(networkId);
        SaveSettings();
    }

    /// <summary>Parties encore ouvertes sur ce PC (y compris la dernière hébergée, d'avant ce suivi).</summary>
    public async Task<IReadOnlyList<ZtNetwork>> GetOpenPartiesAsync()
    {
        var tracked = Settings.OpenParties.ToList();
        if (Settings.LastHostedNetworkId is { } hosted) tracked.Add(hosted);
        var joined = await Local.GetNetworksAsync();
        var ids = ConnectionGuard.OpenParties(tracked, joined.Select(n => n.Id));
        return joined.Where(n => ids.Contains(n.Id)).ToList();
    }

    /// <summary>
    /// « Terminer la partie » : les joueurs perdent l'accès (même s'ils oublient de couper chez eux),
    /// puis ce PC quitte la partie. Le code reste valable pour « Reprendre ».
    /// </summary>
    public async Task EndHostedPartyAsync(string networkId, IProgress<string>? progress = null)
    {
        // Dès maintenant, la surveillance de fond ne republie plus la carte de cette partie.
        if (HostedNetwork?.Id == networkId) HostedNetwork = null;
        try
        {
            // Les joueurs sont retirés de la partie (pas seulement désautorisés) : ils ne traînent pas en faux
            // « Veut rejoindre », et s'ils redemandent après « Reprendre », c'est une vraie demande, signalée.
            // Les bannis restent bannis : la liste des bannis est gardée sur ce PC.
            // Tous les joueurs en même temps : quelques dixièmes de seconde au lieu de plusieurs secondes.
            if (Central is { } central)
            {
                progress?.Report("Liste des joueurs…");
                var others = (await central.ListMembersAsync(networkId)).Where(m => m.NodeId != NodeId).ToList();
                if (others.Count > 0) progress?.Report(others.Count == 1 ? "Retrait du joueur…" : $"Retrait des {others.Count} joueurs…");
                await Task.WhenAll(others.Select(async m =>
                {
                    if (m.Authorized) await NoticeAsync(networkId, m.NodeId, "ended");
                    await central.DeleteMemberAsync(networkId, m.NodeId);
                }));
                // « Sans protection » ne sert qu'au dépannage : la partie terminée repart toujours protégée.
                progress?.Report("Protection remise…");
                try { await central.SetGameOnlyAsync(networkId, true); }
                catch (ZeroTierException e) { Journal.Write($"Protection non remise à la fin de {networkId} : {e.Message}"); }
            }
        }
        finally
        {
            progress?.Report("Fermeture de la connexion et de la carte Discord…");
            await Task.WhenAll(LeavePartyAsync(networkId), UnpublishPartyAsync(networkId));
        }
    }

    /// <summary>« Supprimer la partie » : le réseau ZeroTier, la carte Discord et la connexion, en même temps.</summary>
    public async Task DeleteHostedPartyAsync(string networkId, IProgress<string>? progress = null)
    {
        progress?.Report("Suppression sur ZeroTier et retrait de la carte Discord…");
        if (HostedNetwork?.Id == networkId) HostedNetwork = null;
        if (Settings.LastHostedNetworkId == networkId)
        {
            Settings.LastHostedNetworkId = null;
            SaveSettings();
        }
        await Task.WhenAll(Central!.DeleteNetworkAsync(networkId), UnpublishPartyAsync(networkId), LeavePartyAsync(networkId));
    }

    // ----- Relais Discord (Cloudflare) -----

    private const string RelayTokenTarget = "MKWOnline/RelaySession";

    /// <summary>État de la carte dans #parties (bloc « Carte Discord » de « Ma partie »).</summary>
    public DiscordCard Card { get; } = new();

    public RelayClient? Relay { get; private set; }
    public RelayUser? Me { get; private set; }

    /// <summary>Dernier problème avec le relais (affiché discrètement, jamais en boucle).</summary>
    public string? RelayError { get; private set; }

    /// <summary>Recharge la connexion Discord enregistrée (jeton dans le coffre de Windows).</summary>
    public async Task LoadRelayAsync()
    {
        var token = SecretStore.Read(RelayTokenTarget);
        var url = Settings.EffectiveRelayUrl;
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(url)) return;
        Relay = new RelayClient(url, token);
        try
        {
            Me = await Relay.GetMeAsync();
            await LinkThisPcAsync();
            Journal.Write($"Connecté à Discord : {Me.Username}.");
        }
        catch (RelayException e)
        {
            RelayError = e.Message;
            Journal.Write($"Relais : {e.Message} ({(int?)e.Status})");
            if (e.Status == HttpStatusCode.Unauthorized) SignOut();
        }
        StatusChanged?.Invoke(); // le profil Discord du menu s'affiche tout de suite
    }

    public async Task SignInAsync(string relayUrl)
    {
        var url = RelayClient.NormalizeUrl(relayUrl) ?? throw new ArgumentException("L'adresse du relais doit commencer par https://");
        var token = await DiscordLogin.SignInAsync(url);
        var relay = new RelayClient(url, token);
        Me = await relay.GetMeAsync();
        SecretStore.Save(RelayTokenTarget, token);
        Settings.RelayUrl = url == RelayClient.NormalizeUrl(AppSettings.DefaultRelayUrl) ? null : url; // l'adresse intégrée suit les mises à jour de l'outil
        SaveSettings();
        Relay?.Dispose();
        Relay = relay;
        RelayError = null;
        StatusChanged?.Invoke();
        await LinkThisPcAsync();
    }

    public void SignOut()
    {
        SecretStore.Delete(RelayTokenTarget);
        Relay?.Dispose();
        Relay = null;
        Me = null;
        StatusChanged?.Invoke();
    }

    /// <summary>Ce PC appartient à ce compte Discord : l'hôte verra le vrai pseudo de qui demande à entrer.</summary>
    private async Task LinkThisPcAsync()
    {
        if (Relay is null) return;
        if (NodeId is null) await RefreshStatusAsync();
        if (NodeId is { } node) await Relay.LinkNodeAsync(node);
    }

    /// <summary>
    /// Publie (ou rafraîchit) la carte de la partie et le salon partagé. Limité : seulement si quelque chose
    /// a changé, sinon une fois par minute pour dire au relais que la partie est toujours là.
    /// </summary>
    public async Task PublishPartyAsync(CentralNetwork net, IReadOnlyList<LobbyEntry> lobby, bool userAction = false)
    {
        if (Relay is null) return;
        var mode = MkwOnline.Core.Hosting.PartyMode.FromDescription(net.Description);
        var lang = MkwOnline.Core.Hosting.PartyMode.LangFromDescription(net.Description);
        var version = GameVersion?.Game;
        var mods = MkwOnline.Core.Hosting.PartyMode.ModsFromDescription(net.Description);
        var key = $"{net.Id}|{net.Name}|{mode}|{lang}|{version}|{string.Join(",", mods)}|{string.Join(",", lobby.Select(e => $"{e.NodeId}:{e.State}:{e.Bars}"))}";
        if (!Card.ShouldSend(net.Id, key, DateTime.UtcNow, userAction)) return;
        try
        {
            await Relay.UpsertPartyAsync(net.Id, net.Name.Length > 0 ? net.Name : "Partie", mode, lobby, lang, version, mods);
            if (Card.State != CardState.Published) Journal.Write($"Carte Discord publiée pour {net.Id}.");
            Card.Succeeded(net.Id, key, DateTime.UtcNow);
            RelayError = null;
        }
        catch (RelayException e)
        {
            Journal.Write($"Carte Discord refusée pour {net.Id} : {e.Message} ({(int?)e.Status})");
            Card.Failed(net.Id, key, e, DateTime.UtcNow); // on réessaie à l'heure prévue, pas à chaque actualisation
            // L'attente anti-spam s'affiche dans le bloc « Carte Discord » : pas de message en plus.
            if (Card.State == CardState.Failed && RelayError != e.Message) Post($"Discord : {e.Message}", isError: true);
            RelayError = e.Message;
        }
        finally
        {
            // « Ma partie » et la surveillance de fond publient toutes les deux : jamais deux envois en même temps.
            Card.EndSend();
        }
    }

    public async Task UnpublishPartyAsync(string networkId)
    {
        Card.Reset();
        if (Relay is null) return;
        try { await Relay.EndPartyAsync(networkId); }
        catch (RelayException) { /* déjà retirée, ou le ménage du relais s'en chargera */ }
    }

    /// <summary>Dit au joueur pourquoi il perd l'accès : « ended », « removed » ou « banned ».</summary>
    public async Task NoticeAsync(string networkId, string nodeId, string reason)
    {
        if (Relay is null) return;
        try { await Relay.PostNoticeAsync(networkId, nodeId, reason); }
        catch (RelayException) { /* la fenêtre du joueur restera générique */ }
    }

    /// <summary>Partie hébergée affichée en dernier, et son salon : gardés pour que la carte Discord reste en vie outil réduit.</summary>
    public CentralNetwork? HostedNetwork { get; set; }
    public IReadOnlyList<LobbyEntry> HostedLobby { get; set; } = [];

    /// <summary>Pseudos Discord déjà demandés au relais (Node ID → pseudo, ou null s'il n'y a pas de compte lié).</summary>
    public Dictionary<string, string?> DiscordNames { get; } = [];

    /// <summary>Lien « Rejoindre » reçu de Discord (mkwlan://join/…), à traiter par l'écran Rejoindre.</summary>
    public string? PendingJoin { get; set; }

    /// <summary>Coupe toutes les parties ouvertes par l'outil : celles qu'on héberge sont terminées.</summary>
    public async Task DisconnectAllAsync()
    {
        var hosted = new HashSet<string>();
        if (Central is { } central)
        {
            try { hosted = (await central.ListNetworksAsync()).Select(n => n.Id).ToHashSet(); }
            catch (ZeroTierException) { Post("ZeroTier injoignable : ta connexion est coupée, mais les joueurs gardent leur accès.", isError: true); }
        }
        foreach (var net in await GetOpenPartiesAsync())
        {
            if (hosted.Contains(net.Id))
            {
                try { await EndHostedPartyAsync(net.Id); }
                catch (ZeroTierException) { await LeavePartyAsync(net.Id); }
            }
            else await LeavePartyAsync(net.Id);
        }
        DisableGameLan();
    }

    // ----- Jeu -----

    private bool _gameFirewallOk;

    /// <summary>
    /// Avant de lancer le jeu : le pare-feu doit laisser passer le jeu entre joueurs (UDP 49152 et 35000, 172.30.x.x).
    /// Windows classe chaque partie ZeroTier en réseau « Public » et bloque tout ce qui arrive vers le jeu :
    /// sans cette règle, l'hôte ne reçoit rien des autres. Une seule demande « Oui » de Windows, une fois pour toutes.
    /// </summary>
    public async Task EnsureGameFirewallAsync()
    {
        if (_gameFirewallOk) return;
        if (await Task.Run(PingFirewall.IsAllowed))
        {
            _gameFirewallOk = true;
            return;
        }
        Post("Windows va demander « Oui » : c'est pour que les joueurs puissent te rejoindre dans le jeu. Une seule fois.");
        try
        {
            await PingFirewall.AllowAsync();
            _gameFirewallOk = true;
            Journal.Write("Pare-feu : jeu et ping autorisés entre joueurs.");
        }
        catch (InvalidOperationException e)
        {
            Post($"{e.Message} Sans cette autorisation, les autres joueurs ne pourront pas te rejoindre (Réglages → Pare-feu).", isError: true);
        }
    }

    /// <summary>
    /// Lance le jeu avec l'IP de jeu choisie (ZeroTier de la partie, ou la carte réglée), avec les mods requis
    /// par la partie, plus le mod choisi dans Réglages (un mod perso, par exemple un retour de force, qui ne gêne pas les autres).
    /// </summary>
    public IPAddress LaunchGame(string? zeroTierIp, IEnumerable<string>? partyMods = null)
    {
        var game = Game ?? throw new InvalidOperationException("Choisissez le dossier du jeu dans Réglages.");
        var ip = NetworkAdapters.ResolveLanIp(Settings.AdapterId, zeroTierIp, NetworkAdapters.List())
                 ?? throw new InvalidOperationException("Aucune IP disponible pour le jeu. Vérifiez la carte réseau dans Réglages.");
        // Mods de la partie + mods perso de ce PC (activés dans le jeu, ou choisis dans Réglages) : rien n'est retiré du jeu.
        var personal = game.EnabledMods().ToList();
        if (!string.IsNullOrWhiteSpace(Settings.ModName)) personal.Add(Settings.ModName);
        var mods = GameLauncher.ModsToLoad(partyMods ?? [], personal);
        var missing = MkwOnline.Core.Hosting.PartyMods.Missing(MkwOnline.Core.Hosting.PartyMods.Clean(partyMods), game.ListMods());
        // Le réglage réseau du joueur dans le jeu est noté une fois, avant que l'outil ne le change, pour être remis après la partie.
        if (Settings.GameLanBefore is null)
        {
            Settings.GameLanBefore = GameLauncher.ReadLanSettings(game);
            SaveSettings();
        }
        GameLauncher.Start(game, mods, ip);
        Journal.Write($"Jeu lancé (IP {ip}){(mods.Count > 0 ? ", mods : " + string.Join(", ", GameLauncher.ModArguments(mods, game.ListMods())) : "")}.");
        LastMissingMods = missing;
        return ip;
    }

    /// <summary>Mods requis par la partie qui manquaient au dernier lancement (pour le message affiché).</summary>
    public IReadOnlyList<string> LastMissingMods { get; private set; } = [];

    /// <summary>Message après « Lancer le jeu » : l'IP, ou l'alerte s'il manque un mod requis.</summary>
    public void PostLaunched(IPAddress ip)
    {
        if (LastMissingMods.Count > 0)
            Post($"Le jeu démarre, mais il te manque : {string.Join(", ", LastMissingMods)}. Installe-le dans le dossier mods du jeu.", isError: true);
        else Post($"Le jeu démarre (IP de jeu {ip}).");
    }

    /// <summary>Coupe le mode LAN dans les réglages du jeu (après avoir quitté une partie).</summary>
    public void DisableGameLan()
    {
        // Après la partie : le jeu retrouve exactement le réglage du joueur (menu du jeu), pas « LAN coupé ».
        // Si l'outil n'a rien changé, il ne touche à rien.
        if (Settings.GameLanBefore is not { } before) return;
        if (Game is { } game) GameLauncher.RestoreLanSettings(game, before);
        Settings.GameLanBefore = null;
        SaveSettings();
    }

    public void Dispose()
    {
        _local?.Dispose();
        Central?.Dispose();
    }
}
