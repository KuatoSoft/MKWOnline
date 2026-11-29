using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MkwOnline.App.Services;
using MkwOnline.App.ViewModels;
using MkwOnline.Core.Hosting;
using MkwOnline.Core.Networking;
using MkwOnline.Core.Relay;
using Validation = MkwOnline.Core.Validation;

namespace MkwOnline.App.Views;

/// <summary>
/// Écran « Rejoindre » : entrer le code d'une partie, voir son état, lancer le jeu.
/// Une fois accepté, la partie s'affiche comme « Ma partie » : les joueurs, le code, la connexion.
/// </summary>
public partial class JoinView : UserControl, IPage
{
    /// <summary>Places de l'offre gratuite ZeroTier, si le relais ne donne pas le maximum.</summary>
    private const int DefaultMaxPlayers = 10;

    private AppServices _s = null!;
    private IReadOnlyList<JoinedRow> _rows = [];

    public JoinView() => InitializeComponent();

    public void Attach(AppServices services) => _s = services;

    public async Task RefreshAsync()
    {
        var networks = await _s.Local.GetNetworksAsync();
        _rows = networks.Select(n => new JoinedRow(n, IsOpen(n.Id))).ToList();
        JoinedList.ItemsSource = _rows;
        JoinEmpty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        JoinedTable.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var ready = _rows.FirstOrDefault(r => r.IsReady && r.Id != _s.Settings.LastHostedNetworkId);
        ShowReady(ready);
        await RefreshRelayAsync(ready);

        // Vrai ping vers l'hôte, qui est toujours à la .1 de la partie.
        if (ready is not null && HostPolicy.HostIpFor(ready.Ip) is { } hostIp)
        {
            var ms = (await _pings.MeasureAsync([hostIp])).GetValueOrDefault(hostIp);
            ReadyBars.Bars = PingMeter.Bars(ms);
            ReadyPing.Text = ms is { } v ? $"{v} ms" : "—";
            ReadyBars.ToolTip = ms is { } t ? $"Ping vers l'hôte : {t} ms" : "Ping inconnu : l'hôte ne répond pas encore au ping.";
        }
    }

    private readonly PingMeter _pings = new();

    /// <summary>La partie rejointe (pas celle que l'on héberge) prend le haut de l'écran.</summary>
    private void ShowReady(JoinedRow? row)
    {
        var joined = row is not null;
        ReadyArea.Visibility = joined ? Visibility.Visible : Visibility.Collapsed;
        // Dans une partie, on ne voit que la partie : la liste des joueurs prend toute la hauteur (les 10 tiennent).
        Grid.SetRowSpan(ReadyArea, joined ? 4 : 1);
        JoinHeader.Visibility = JoinCard.Visibility = ListsGrid.Visibility = joined ? Visibility.Collapsed : Visibility.Visible;
        if (row is null) return;
        ReadyName.Text = row.Name;
        ReadyIp.Text = row.Ip ?? "—";
        if (ReadyCode.Text != row.Id) ReadyCode.Text = row.Id;
        ReadyLaunch.Tag = row.Id;
        ReadyLeave.Tag = row.Id;
    }

    /// <summary>Mods requis par la partie rejointe (null : inconnus, partie non annoncée sur Discord).</summary>
    private IReadOnlyList<string>? _partyMods;

    /// <summary>Joueurs, places et infos de la partie, d'après le salon partagé du relais.</summary>
    private void ShowLobby(JoinedRow ready, RelayLobby? lobby)
    {
        var players = lobby is null ? [] : LobbyOrder.ForPlayer(lobby.Players, _s.NodeId);
        LobbyList.ItemsSource = players.Select(p => new LobbyPlayerVm(p, _s.NodeId, ready.Ip)).ToList();
        LobbyList.Visibility = players.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LobbyEmpty.Visibility = players.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        LobbyEmpty.Text = _s.Relay is null
            ? "Connecte-toi à Discord (Réglages) pour voir les autres joueurs de la partie."
            : "L'hôte n'a pas annoncé sa partie sur Discord : la liste des joueurs n'est pas disponible.";

        _partyMods = lobby?.Party.Mods is { } required ? PartyMods.Clean(required) : null;
        if (lobby is { Party: var party })
        {
            var mine = _s.GameVersion?.Game;
            var mismatch = party.GameVersion is { } hv && mine is not null && mine != hv;
            var missing = PartyMods.Missing(_partyMods ?? [], _s.Game?.ListMods() ?? []);
            var mods = _partyMods is { Count: > 0 } m ? "  ·  mods : " + string.Join(", ", m) : "";
            ReadyInfo.Text = mismatch
                ? $"⚠ L'hôte joue en {party.GameVersion}, toi en {mine} : vous ne vous verrez pas dans le jeu. Il faut la même version."
                : missing.Count > 0
                    ? $"⚠ Mod requis absent de ton jeu : {string.Join(", ", missing)}. Installe-le dans le dossier mods du jeu."
                    : $"Hôte {party.Host.Name}  ·  {party.Mode}{(party.GameVersion is { } v ? "  ·  jeu " + v : "")}{mods}  ·  {PartyLang.Label(party.Lang)}{(party.Region is { } r ? "  ·  " + r : "")}";
            ReadyInfo.SetResourceReference(TextBlock.ForegroundProperty, mismatch || missing.Count > 0 ? "Warn" : "Fg3");
            var max = party.MaxPlayers > 0 ? party.MaxPlayers : DefaultMaxPlayers;
            var count = Math.Min(max, players.Count);
            PlayersCount.Text = $"{count} / {max}";
            PlayersFill.Width = new GridLength(count, GridUnitType.Star);
            PlayersRest.Width = new GridLength(max - count, GridUnitType.Star);
            PlayersBlock.Visibility = Visibility.Visible;
        }
        else
        {
            ReadyInfo.Text = "Tu es dans la partie.";
            PlayersBlock.Visibility = Visibility.Collapsed;
        }
    }

    private async Task JoinAsync()
    {
        var id = Validation.NormalizeNetworkId(JoinIdBox.Text);
        if (id is null)
        {
            ShowFeedback("Code invalide : 16 caractères, chiffres 0 à 9 et lettres a à f.", Tone.Bad);
            return;
        }
        await JoinFromLinkAsync(id);
    }

    /// <summary>Rejoindre par le bouton « Rejoindre » de Discord ou de la liste des parties.</summary>
    public async Task JoinFromLinkAsync(string networkId)
    {
        if (Validation.NormalizeNetworkId(networkId) is not { } id) return;
        await _s.JoinPartyAsync(id);
        JoinIdBox.Clear();
        // Partie en pause (hôte absent) : on le dit, sinon le joueur attend une réponse qui ne peut pas venir.
        if (_s.Relay is { } relay)
        {
            try { _parties = await relay.ListPartiesAsync(); _partiesAt = DateTime.UtcNow; RememberOpen(); }
            catch (RelayException) { /* inconnu : message habituel */ }
        }
        ShowFeedback(IsOpen(id) == false
            ? "Demande envoyée. La partie est en pause : l'hôte verra ta demande quand il la reprendra."
            : "Demande envoyée. Attendez que l'hôte vous accepte.", IsOpen(id) == false ? Tone.Warn : Tone.Ok);
        await RefreshAsync();
    }

    private void JoinParty_Click(object sender, RoutedEventArgs e)
        => Ui.Fire(_s, () => JoinFromLinkAsync((string)((Button)sender).Tag));

    // ----- Relais : salon partagé et parties ouvertes -----

    private DateTime _partiesAt;

    private async Task RefreshRelayAsync(JoinedRow? ready)
    {
        if (_s.Relay is not { } relay)
        {
            if (ready is not null) ShowLobby(ready, null);
            PartiesPanel.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            if (ready is not null) ShowLobby(ready, await relay.GetLobbyAsync(ready.Id));

            if (DateTime.UtcNow - _partiesAt > TimeSpan.FromSeconds(15)) // la liste n'a pas besoin d'être plus fraîche
            {
                _partiesAt = DateTime.UtcNow;
                _parties = await relay.ListPartiesAsync();
                RememberOpen();
                ShowParties();
                PartiesPanel.Visibility = Visibility.Visible;
            }
        }
        catch (RelayException) { /* relais indisponible : le reste de l'écran marche */ }
    }

    private IReadOnlyList<RelayParty> _parties = [];

    /// <summary>
    /// La partie est-elle ouverte par son hôte ? D'après la liste du relais (les parties en pause n'y sont pas).
    /// Null si on ne sait pas : pas de Discord, liste pas encore lue, ou liste pleine (le relais en donne 50 au plus).
    /// Une partie jamais vue ouverte (hôte sans Discord, par exemple) n'est pas déclarée « en pause » : on ne sait pas.
    /// </summary>
    private bool? IsOpen(string networkId)
    {
        if (_s.Relay is null || _partiesAt == default || _parties.Count >= 50) return null;
        if (_parties.Any(p => p.NetworkId == networkId)) return true;
        return _seenOpen.Contains(networkId) ? false : null;
    }

    /// <summary>Parties vues ouvertes dans la liste du relais (depuis le lancement de l'outil).</summary>
    private readonly HashSet<string> _seenOpen = [];

    private void RememberOpen() => _seenOpen.UnionWith(_parties.Select(p => p.NetworkId));

    /// <summary>Parties ouvertes, filtrées par langue parlée (Toutes / FR / EN).</summary>
    private void ShowParties()
    {
        var filter = FilterFr.IsChecked == true ? "fr" : FilterEn.IsChecked == true ? "en" : null;
        var shown = _parties.Where(p => filter is null || PartyLang.Normalize(p.Lang) == filter).ToList();
        PartiesList.ItemsSource = shown.Select(p => new
        {
            p.NetworkId,
            p.Name,
            LangShort = PartyLang.Short(p.Lang),
            LangLabel = $"Partie en {PartyLang.Label(p.Lang)}",
            Details = $"{p.Host.Name} · {p.Mode}{VersionNote(p.GameVersion)}{ModsNote(p.Mods)} · {p.Players}/{p.MaxPlayers}{(p.Region is { } r ? " · " + r : "")}",
            CanJoin = p.Players < p.MaxPlayers && _rows.All(j => j.Id != p.NetworkId),
        }).ToList();
        PartiesEmpty.Text = _parties.Count == 0 ? "Aucune partie ouverte pour l'instant." : "Aucune partie ouverte dans cette langue.";
        PartiesEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LangFilter_Click(object sender, RoutedEventArgs e) => ShowParties();

    /// <summary>« · mods : A, B », avec un ⚠ s'il en manque un sur ce PC.</summary>
    private string ModsNote(IReadOnlyList<string>? mods)
    {
        var list = PartyMods.Clean(mods);
        if (list.Count == 0) return "";
        var missing = PartyMods.Missing(list, _s.Game?.ListMods() ?? []);
        return missing.Count > 0 ? $" · ⚠ mods : {string.Join(", ", list)} (il te manque {string.Join(", ", missing)})" : $" · mods : {string.Join(", ", list)}";
    }

    /// <summary>« · jeu 1.8.0 », avec un ⚠ si ce n'est pas la version de ce PC (en LAN, seules les mêmes versions se voient).</summary>
    private string VersionNote(string? hostVersion)
    {
        if (hostVersion is null) return "";
        var mine = _s.GameVersion?.Game;
        return mine is not null && mine != hostVersion ? $" · ⚠ jeu {hostVersion} (toi {mine})" : $" · jeu {hostVersion}";
    }

    private void ShowFeedback(string text, string tone)
    {
        JoinFeedback.Text = text;
        JoinFeedback.Tag = tone;
        JoinFeedback.Visibility = Visibility.Visible;
    }

    private void JoinButton_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, JoinAsync);

    private void JoinIdBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Ui.Fire(_s, JoinAsync);
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (ReadyCode.Text.Length == 0) return;
        try
        {
            Clipboard.SetText(ReadyCode.Text);
            _s.Post("Code copié.");
        }
        catch (COMException)
        {
            ReadyCode.Focus();
            ReadyCode.SelectAll();
            _s.Post("Copie impossible : le code est sélectionné, faites Ctrl+C.", isError: true);
        }
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        var row = _rows.FirstOrDefault(r => r.Id == (string)((Button)sender).Tag);
        if (row is null) return;
        Ui.Fire(_s, async () =>
        {
            await _s.EnsureGameFirewallAsync();
            var ip = _s.LaunchGame(row.Ip, _partyMods);
            _s.PostLaunched(ip);
        });
    }

    private void Leave_Click(object sender, RoutedEventArgs e)
    {
        var id = (string)((Button)sender).Tag;
        Ui.Fire(_s, async () =>
        {
            await _s.LeavePartyAsync(id);
            _s.DisableGameLan();
            _s.Post("Partie quittée.");
            await RefreshAsync();
        });
    }
}
