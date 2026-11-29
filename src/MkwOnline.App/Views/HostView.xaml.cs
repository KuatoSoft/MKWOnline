using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MkwOnline.App.Services;
using MkwOnline.App.ViewModels;
using Validation = MkwOnline.Core.Validation;
using MkwOnline.Core.Game;
using MkwOnline.Core.Hosting;
using MkwOnline.Core.Networking;
using MkwOnline.Core.Relay;
using MkwOnline.Core.ZeroTier;
using Lang = MkwOnline.App.Theme.Lang;

namespace MkwOnline.App.Views;

/// <summary>
/// Écran « Ma partie » (hôte) : token ZeroTier, création de partie, acceptation des joueurs, ban, fin de partie.
/// Règle clé : personne n'est accepté sans un clic de l'hôte.
/// </summary>
public partial class HostView : UserControl, IPage
{
    private const string ZeroTierSite = "https://my.zerotier.com/account";

    /// <summary>Appareils de l'offre gratuite ZeroTier, hôte compris.</summary>
    private const int FreeDevices = 10;

    private AppServices _s = null!;
    private IReadOnlyList<CentralNetwork> _sessions = [];
    private bool _sessionsLoaded;
    private Func<Task>? _pendingConfirm;

    public HostView()
    {
        InitializeComponent();
        // Le compte à rebours de la carte avance chaque seconde, sans rien demander au réseau.
        _cardTimer.Tick += (_, _) => ShowCard();
        IsVisibleChanged += (_, _) => { if (IsVisible) _cardTimer.Start(); else _cardTimer.Stop(); };
    }

    // ----- Bloc « Carte Discord » -----

    private readonly System.Windows.Threading.DispatcherTimer _cardTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private void ShowCard()
    {
        var card = _s.Card;
        var show = !_busy && _s.Relay is not null && _joined && Selected is { } net && (card.NetworkId is null || card.NetworkId == net.Id);
        CardBlock.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        var now = DateTime.UtcNow;
        var left = card.Remaining(now);
        CardDot.Visibility = card.State == CardState.Published ? Visibility.Visible : Visibility.Collapsed;
        CardIcon.Visibility = card.State == CardState.Published ? Visibility.Collapsed : Visibility.Visible;
        CardIcon.Data = (Geometry)FindResource(card.State == CardState.Failed ? "Ic.Alert" : "Ic.Clock");
        CardIcon.SetResourceReference(ForegroundProperty, card.State switch { CardState.Failed => "Bad", CardState.Waiting => "Warn", _ => "Fg3" });
        CardTrack.Visibility = card.State == CardState.Waiting ? Visibility.Visible : Visibility.Collapsed;
        CardRetry.Visibility = card.State == CardState.Failed ? Visibility.Visible : Visibility.Collapsed;

        switch (card.State)
        {
            case CardState.Published:
                CardTitle.Text = "Publiée sur Discord";
                CardHint.Text = card.UpdatedAt is { } at ? $"Mise à jour {DiscordCard.Ago(now - at)}" : "";
                break;
            case CardState.Waiting:
                CardTitle.Text = left > TimeSpan.Zero ? $"Publiée dans {DiscordCard.Countdown(left)}" : "Publication…";
                CardHint.Text = $"Une annonce toutes les {DiscordCard.AnnounceGap.TotalMinutes:0} min. Rien à faire, ça part tout seul.";
                var progress = card.WaitProgress(now);
                CardFill.Width = new GridLength(progress, GridUnitType.Star);
                CardRest.Width = new GridLength(1 - progress, GridUnitType.Star);
                break;
            case CardState.Failed:
                CardTitle.Text = "Pas publiée";
                CardHint.Text = left > TimeSpan.Zero
                    ? $"{card.Problem} Nouvel essai dans {(left.TotalSeconds > 60 ? $"{Math.Ceiling(left.TotalMinutes)} min" : $"{Math.Ceiling(left.TotalSeconds)} s")}."
                    : $"{card.Problem} Nouvel essai…";
                break;
            default:
                CardTitle.Text = "Publication…";
                CardHint.Text = "La carte part sur Discord.";
                break;
        }
    }

    private void CardRetry_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (Selected is not { } net || !_joined) return;
        await _s.PublishPartyAsync(net, _s.HostedLobby, userAction: true);
        ShowCard();
    });

    public void Attach(AppServices services) => _s = services;

    private CentralNetwork? Selected => SessionCombo.SelectedItem as CentralNetwork;

    public async Task RefreshAsync()
    {
        if (_busy) return; // pendant « Terminer » ou « Supprimer », on n'actualise pas une partie en train de disparaître

        var hasKey = _s.Central is not null;
        KeyPanel.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
        HostPanel.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
        if (!hasKey)
        {
            _sessionsLoaded = false;
            return;
        }

        if (!_sessionsLoaded) await LoadSessionsAsync();
        else await RefreshMembersAsync();
    }

    // ----- Token ZeroTier -----

    private void OpenZeroTier_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(ZeroTierSite) { UseShellExecute = true });

    private void SaveKey_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        await _s.SaveCentralKeyAsync(KeyBox.Password);
        KeyBox.Clear();
        _sessionsLoaded = false;
        _s.Post("Token enregistré, chiffré par Windows.");
        await RefreshAsync();
    });

    // ----- Parties -----

    private async Task LoadSessionsAsync(string? selectId = null)
    {
        _sessions = await _s.Central!.ListNetworksAsync();
        _sessionsLoaded = true;
        SessionCombo.ItemsSource = _sessions;
        NoSessionText.Visibility = _sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SessionArea.Visibility = _sessions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        var wanted = selectId ?? _s.Settings.LastHostedNetworkId;
        SessionCombo.SelectedItem = _sessions.FirstOrDefault(n => n.Id == wanted) ?? _sessions.FirstOrDefault();
    }

    private void SessionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (Selected is not { } net) return;
        HideConfirm();
        _s.Settings.LastHostedNetworkId = net.Id;
        _s.SaveSettings();

        // On ne se connecte plus tout seul : une partie terminée attend « Reprendre ».
        await RefreshMembersAsync();
    });

    private void Reload_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, () => LoadSessionsAsync(Selected?.Id));

    /// <summary>La même fenêtre sert à créer une partie et à modifier celle qui est choisie (null = création).</summary>
    private string? _editingId;

    private void NewSession_Click(object sender, RoutedEventArgs e) => OpenSessionDialog(null);

    private void EditSession_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } net) OpenSessionDialog(net);
    }

    private void OpenSessionDialog(CentralNetwork? editing)
    {
        _editingId = editing?.Id;
        SessionDialogTitle.Text = editing is null ? "Nouvelle partie" : "Modifier la partie";
        SessionDialogAction.Text = editing is null ? "Créer la partie" : "Enregistrer";
        SessionDialogIcon.Data = (Geometry)FindResource(editing is null ? "Ic.Plus" : "Ic.Check");
        NewNameBox.Text = editing?.Name ?? "Soirée 150cc";
        var mode = editing is null ? PartyMode.Default : PartyMode.FromDescription(editing.Description);
        foreach (var radio in ModeButtons) radio.IsChecked = (string)radio.Content == mode;
        var lang = editing is null ? PartyLang.Default : PartyMode.LangFromDescription(editing.Description);
        LangFr.IsChecked = lang == "fr";
        LangEn.IsChecked = lang == "en";
        ShowModChoices(editing);
        NewSessionOverlay.Visibility = Visibility.Visible;
        NewNameBox.Focus();
        NewNameBox.SelectAll();
    }

    private void CancelNewSession_Click(object sender, RoutedEventArgs e) => NewSessionOverlay.Visibility = Visibility.Collapsed;

    private void NewNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) CreateSession_Click(sender, e);
        else if (e.Key == Key.Escape) CancelNewSession_Click(sender, e);
    }

    private RadioButton[] ModeButtons => [Mode50, Mode100, Mode150];

    private string SelectedMode()
        => ModeButtons.FirstOrDefault(r => r.IsChecked == true)?.Content as string ?? PartyMode.Default;

    private string SelectedLang() => LangEn.IsChecked == true ? "en" : "fr";

    /// <summary>
    /// Mods installés dans le dossier du jeu, en pastilles à cocher. Cochés au départ : ceux de la partie (modification),
    /// sinon ceux déjà activés dans le jeu. Un mod requis mais plus installé reste proposé, pour pouvoir le décocher.
    /// </summary>
    private void ShowModChoices(CentralNetwork? editing)
    {
        ModsPanel.Children.Clear();
        var installed = _s.Game?.ListMods() ?? [];
        var chosen = editing is null ? _s.Game?.EnabledMods() ?? [] : PartyMode.ModsFromDescription(editing.Description);
        var names = installed.Concat(chosen.Where(c => !installed.Contains(c, StringComparer.OrdinalIgnoreCase)))
            .Where(PartyMods.IsValid).Take(12).ToList();
        foreach (var name in names)
            ModsPanel.Children.Add(new System.Windows.Controls.Primitives.ToggleButton
            {
                Content = name,
                Style = (Style)FindResource("Chip"),
                IsChecked = chosen.Contains(name, StringComparer.OrdinalIgnoreCase),
            });
        ModsNote.Text = names.Count == 0
            ? "Aucun mod installé dans le dossier du jeu."
            : $"Les joueurs doivent avoir les mêmes mods installés. {PartyMods.Max} au plus. Affichés sur la carte Discord.";
    }

    private IReadOnlyList<string> SelectedMods()
        => PartyMods.Clean(ModsPanel.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>()
            .Where(t => t.IsChecked == true).Select(t => (string)t.Content));

    private void CreateSession_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        var name = new string(NewNameBox.Text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0)
        {
            _s.Post("Donnez un nom à la partie.", isError: true);
            return;
        }
        var central = _s.Central!;

        // Modification : nom et mode changent, les joueurs restent connectés, la carte Discord est mise à jour sur place.
        if (_editingId is { } editId)
        {
            var updated = await central.UpdateNetworkAsync(editId, name, PartyMode.Describe(SelectedMode(), SelectedLang(), SelectedMods()));
            NewSessionOverlay.Visibility = Visibility.Collapsed;
            if (_joined) await _s.PublishPartyAsync(updated, _s.HostedLobby, userAction: true);
            _s.Post($"Partie modifiée : « {name} » · {SelectedMode()} · {PartyLang.Label(SelectedLang())}{(SelectedMods() is { Count: > 0 } m ? " · mods : " + string.Join(", ", m) : "")}.");
            await LoadSessionsAsync(editId);
            return;
        }

        var octet = ZeroTierCentral.FreeSubnetOctet(await central.ListNetworksAsync());
        var created = await central.CreateNetworkAsync(name, PartyMode.Describe(SelectedMode(), SelectedLang(), SelectedMods()), octet);
        await _s.JoinPartyAsync(created.Id);
        NewSessionOverlay.Visibility = Visibility.Collapsed;
        _s.Post($"Partie « {name} » créée. Donnez le code aux joueurs.");
        await LoadSessionsAsync(created.Id);
    });

    // ----- Joueurs -----

    private async Task RefreshMembersAsync()
    {
        if (Selected is not { } net || _s.Central is not { } central) return;
        if (_s.NodeId is null) await _s.RefreshStatusAsync();
        _joined = (await _s.Local.GetNetworksAsync()).Any(n => n.Id == net.Id);
        ShowEndOrResume();
        ShowShield(net);

        var policy = HostPolicy.Evaluate(await central.ListMembersAsync(net.Id), _s.NodeId, _s.Bans.Nodes, _s.Settings.PlayerName);
        var changed = false;
        if (policy.AuthorizeHost && _s.NodeId is { } me)
        {
            await central.SetAuthorizedAsync(net.Id, me, true);
            changed = true;
        }
        if (policy.RenameHostTo is { } myName && _s.NodeId is { } self)
        {
            await central.RenameMemberAsync(net.Id, self, myName);
            changed = true;
        }
        // L'hôte passe à la .1 de sa partie (jamais pendant que le jeu tourne : son IP changerait en pleine course).
        if (!GameInstall.IsRunning() && _s.NodeId is { } hostNode
            && HostPolicy.HostIpToAssign(policy.Rows.Select(r => r.Member), hostNode) is { } hostIp)
        {
            await central.SetMemberIpAsync(net.Id, hostNode, hostIp);
            changed = true;
        }
        foreach (var banned in policy.ToDeauthorize)
        {
            await central.SetAuthorizedAsync(net.Id, banned, false);
            changed = true;
        }
        // Pseudo Discord des joueurs qui n'ont pas encore de nom (compte lié à leur PC via le relais).
        if (_s.Relay is { } relay)
        {
            foreach (var row in policy.Rows.Where(r => r.State != MemberState.Host && r.Member.Name.Length == 0))
            {
                if (!_s.DiscordNames.TryGetValue(row.Member.NodeId, out var discordName))
                {
                    try { discordName = (await relay.GetNodeAsync(row.Member.NodeId))?.Username; }
                    catch (RelayException) { continue; }
                    _s.DiscordNames[row.Member.NodeId] = discordName;
                }
                if (Validation.CleanPlayerName(discordName) is { } clean)
                {
                    await central.RenameMemberAsync(net.Id, row.Member.NodeId, clean);
                    changed = true;
                }
            }
        }
        if (changed) policy = HostPolicy.Evaluate(await central.ListMembersAsync(net.Id), _s.NodeId, _s.Bans.Nodes, _s.Settings.PlayerName);

        IReadOnlyList<ZtPeer> peers = [];
        try { peers = await _s.Local.GetPeersAsync(); }
        catch (ZeroTierException) { /* chemin inconnu : on affiche le reste */ }
        var peerByNode = peers.ToDictionary(p => p.NodeId);

        // Vrai ping vers chaque joueur accepté (seulement si on est en ligne dans la partie).
        var pingIps = _joined
            ? policy.Rows.Where(r => r.State == MemberState.Accepted && r.Member.IPv4 is not null).Select(r => r.Member.IPv4!)
            : [];
        var pings = await _pings.MeasureAsync(pingIps);

        MemberList.ItemsSource = policy.Rows.Select(r => new MemberVm(r, peerByNode.GetValueOrDefault(r.Member.NodeId),
            r.Member.IPv4 is { } ip ? pings.GetValueOrDefault(ip) : null)).ToList();

        // Carte Discord + salon partagé : seulement quand la partie est en ligne. Aucun nom ni IP envoyés.
        _s.HostedNetwork = _joined ? net : null;
        _s.HostedLobby = policy.Rows.Where(r => r.State != MemberState.Banned).Select(r => new LobbyEntry(r.Member.NodeId,
            r.State switch { MemberState.Host => "host", MemberState.Accepted => "accepted", _ => "pending" },
            r.State == MemberState.Host ? 4 : PingMeter.Bars(r.Member.IPv4 is { } i ? pings.GetValueOrDefault(i) : null))).ToList();
        if (_joined) await _s.PublishPartyAsync(net, _s.HostedLobby);

        ShowCard();

        var accepted = policy.Rows.Count(r => r.State is MemberState.Accepted or MemberState.Host);
        var pending = policy.Rows.Count(r => r.State == MemberState.Pending);
        SessionTitle.Text = net.Name.Length > 0 ? net.Name : "(sans nom)";
        var about = $"Mode : {PartyMode.FromDescription(net.Description)}  ·  {PartyLang.Label(PartyMode.LangFromDescription(net.Description))}"
            + (_s.GameVersion is { } gv ? $"  ·  jeu {gv.Game}" : "")
            + (PartyMode.ModsFromDescription(net.Description) is { Count: > 0 } mods ? $"  ·  mods : {string.Join(", ", mods)}" : "");
        ShowInfo(net, pending > 0
            ? $"{about}  ·  {pending} demande(s) en attente"
            : $"{about}  ·  sous-réseau {string.Join(", ", net.Routes)}");
        SessionCode.Text = net.Id;
        PlayersCount.Text = $"{accepted} / {FreeDevices}";
        var track = ((FrameworkElement)PlayersBar.Parent).ActualWidth;
        PlayersBar.Width = track * Math.Min(1.0, accepted / (double)FreeDevices);
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => OnMember(sender, async (net, node) =>
    {
        await _s.Central!.SetAuthorizedAsync(net, node, true);
        _s.Post("Joueur accepté.");
    });

    private void Refuse_Click(object sender, RoutedEventArgs e) => OnMember(sender, async (net, node) =>
    {
        _s.Joins.MarkHandled(node); // son PC va redemander tout seul : pas de nouveau son
        await _s.Central!.DeleteMemberAsync(net, node);
        _s.Post("Demande refusée. Pour le bloquer pour de bon : Bannir.");
    });

    private void Ban_Click(object sender, RoutedEventArgs e) => OnMember(sender, async (net, node) =>
    {
        var name = (MemberList.ItemsSource as IEnumerable<MemberVm>)?.FirstOrDefault(m => m.NodeId == node)?.RawName;
        _s.Bans.Add(node, name);
        await _s.NoticeAsync(net, node, "banned");
        await _s.Central!.SetAuthorizedAsync(net, node, false);
        _s.Post("Joueur banni. Il ne sera plus jamais accepté. Par erreur ? Réglages → Joueurs bannis.");
    });

    private void Unban_Click(object sender, RoutedEventArgs e) => OnMember(sender, (_, node) =>
    {
        _s.Bans.Remove(node);
        _s.Post("Joueur débanni. Il est en attente : acceptez-le si vous voulez.");
        return Task.CompletedTask;
    });

    // ----- Renommer un joueur -----

    private string? _renameNetwork;
    private string? _renameNodeId;

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } net) return;
        var node = (string)((Button)sender).Tag;
        var current = (MemberList.ItemsSource as IEnumerable<MemberVm>)?.FirstOrDefault(m => m.NodeId == node);
        _renameNetwork = net.Id;
        _renameNodeId = node;
        RenameNode.Text = node;
        RenameBox.Text = current?.RawName ?? "";
        RenameOverlay.Visibility = Visibility.Visible;
        RenameBox.Focus();
        RenameBox.SelectAll();
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SaveRename_Click(sender, e);
        else if (e.Key == Key.Escape) CancelRename_Click(sender, e);
    }

    private void CancelRename_Click(object sender, RoutedEventArgs e) => RenameOverlay.Visibility = Visibility.Collapsed;

    private void SaveRename_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (_renameNetwork is not { } net || _renameNodeId is not { } node) return;
        var name = Validation.CleanPlayerName(RenameBox.Text) ?? "";
        await _s.Central!.RenameMemberAsync(net, node, name);
        RenameOverlay.Visibility = Visibility.Collapsed;
        _s.Post(name.Length > 0 ? $"Joueur renommé : {name}." : "Nom du joueur retiré.");
        await RefreshMembersAsync();
    });

    private void OnMember(object sender, Func<string, string, Task> action)
    {
        if (Selected is not { } net) return;
        var node = (string)((Button)sender).Tag;
        Ui.Fire(_s, async () =>
        {
            await action(net.Id, node);
            await RefreshMembersAsync();
        });
    }

    // ----- Actions sur la partie -----

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } net) return;
        try
        {
            Clipboard.SetText(net.Id);
            _s.Post("Code copié.");
        }
        catch (COMException)
        {
            SessionCode.Focus();
            SessionCode.SelectAll();
            _s.Post("Copie impossible : le code est sélectionné, faites Ctrl+C.", isError: true);
        }
    }

    private void Launch_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (Selected is not { } net) return;
        var mine = (await _s.Local.GetNetworksAsync()).FirstOrDefault(n => n.Id == net.Id);
        await _s.EnsureGameFirewallAsync();
        var ip = _s.LaunchGame(mine?.IPv4, PartyMode.ModsFromDescription(net.Description));
        _s.PostLaunched(ip);
    });

    private readonly PingMeter _pings = new();

    /// <summary>Ce PC est-il connecté à la partie choisie ? Non = partie terminée, à reprendre.</summary>
    private bool _joined;

    private (bool GameOnly, string Lang)? _shieldTipState;

    private void ShowShield(CentralNetwork net)
    {
        ShieldOn.IsChecked = net.GameOnly;
        ShieldOff.IsChecked = !net.GameOnly;
        // Bulles d'aide : ce que fait le bouton, et surtout QUAND l'utiliser (protection = toujours ; sans = dépannage).
        // Refaites seulement si l'état ou la langue change : l'écran se rafraîchit toutes les 4 s, et une bulle
        // remplacée se ferme aussitôt (elle n'aurait jamais le temps de s'afficher).
        var tipState = (net.GameOnly, Lang.Current);
        if (_shieldTipState == tipState) return;
        _shieldTipState = tipState;
        ShieldOn.ToolTip = ShieldTip(net.GameOnly ? "Shield.On.Title" : "Shield.Enable.Title", "Shield.On.Text", "Shield.On.When");
        ShieldOff.ToolTip = net.GameOnly
            ? ShieldTip("Shield.Off.Title", "Shield.Off.Text", "Shield.Off.When")
            : ShieldTip("Shield.IsOff.Title", "Shield.IsOff.Text", "Shield.IsOff.When");
    }

    /// <summary>Bulle d'aide en trois parties : titre en gras, explication, puis « quand l'utiliser ».</summary>
    private static StackPanel ShieldTip(string title, string text, string when)
    {
        TextBlock Line(string key, bool bold = false, double top = 0, double opacity = 1) => new()
        {
            Text = Lang.T(key), TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontSize = bold ? 13.5 : 12.5, LineHeight = 18, Margin = new Thickness(0, top, 0, 0), Opacity = opacity,
        };
        return new StackPanel
        {
            MaxWidth = 330, Margin = new Thickness(2, 4, 2, 4),
            Children = { Line(title, bold: true), Line(text, top: 6), Line(when, top: 8, opacity: 0.8) },
        };
    }

    /// <summary>Sans protection, on le rappelle sous le titre, en orange : ça ne doit jamais passer inaperçu.</summary>
    private void ShowInfo(CentralNetwork net, string text)
    {
        SessionInfo.Text = net.GameOnly ? text : $"{text}  ·  sans protection";
        SessionInfo.SetResourceReference(TextBlock.ForegroundProperty, net.GameOnly ? "Fg3" : "Warn");
    }

    private void Shield_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (Selected is not { } net) return;
        var on = sender == ShieldOn;
        if (on == net.GameOnly) return;
        await _s.Central!.SetGameOnlyAsync(net.Id, on);
        _s.Post(Lang.T(on ? "Shield.Posted.On" : "Shield.Posted.Off"), isError: !on);
        await LoadSessionsAsync(net.Id);
    });

    private void ShowEndOrResume()
    {
        LiveBadge.Visibility = _joined ? Visibility.Visible : Visibility.Collapsed;
        EndedBadge.Visibility = _joined ? Visibility.Collapsed : Visibility.Visible;
        EndButton.Style = (Style)FindResource(_joined ? "BtnDanger" : "BtnPrimary");
        EndIcon.Data = (Geometry)FindResource(_joined ? "Ic.Stop" : "Ic.Play");
        EndIcon.SetResourceReference(ForegroundProperty, _joined ? "Bad" : "AccentFg");
        EndText.Text = _joined ? "Terminer la partie" : "Reprendre la partie";
        EndHint.Text = _joined
            ? "Coupe ta connexion et retire l'accès à tous les joueurs. Le code reste valable."
            : "Partie terminée. Reprendre te reconnecte : les joueurs redemandent, tu acceptes.";
    }

    private void EndSession_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } net) return;
        if (!_joined)
        {
            Ui.Fire(_s, async () =>
            {
                await _s.JoinPartyAsync(net.Id);
                _joined = true;
                await _s.PublishPartyAsync(net, _s.HostedLobby, userAction: true);
                _s.Post("Partie reprise. Acceptez les joueurs qui redemandent.");
                await RefreshMembersAsync();
            });
            return;
        }
        AskConfirm("Terminer la partie ? Les joueurs perdent l'accès. Le code reste valable.", async () =>
        {
            await RunBusyAsync("Fin de la partie en cours…", async progress =>
            {
                await _s.EndHostedPartyAsync(net.Id, progress);
                _s.DisableGameLan();
            });
            _s.Post("Partie terminée : plus personne n'est connecté. « Reprendre » la rouvre.");
            await RefreshMembersAsync();
        }, EndButton);
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => OnMember(sender, async (net, node) =>
    {
        await _s.NoticeAsync(net, node, "removed");
        // Retiré de la partie (comme « Terminer ») : il ne traîne pas en faux « Veut rejoindre », et son PC qui redemande
        // tout seul ne déclenche ni son ni message. S'il redemande vraiment plus tard, c'est une vraie demande.
        _s.Joins.MarkHandled(node);
        await _s.Central!.DeleteMemberAsync(net, node);
        _s.Post("Joueur retiré. Il peut redemander à entrer (Bannir pour le bloquer).");
    });

    private void DeleteSession_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } net) return;
        AskConfirm($"Supprimer « {SessionTitle.Text} » sur ZeroTier ? Son code ne marchera plus.", async () =>
        {
            await RunBusyAsync("Suppression de la partie…", progress => _s.DeleteHostedPartyAsync(net.Id, progress));
            _s.Post("Partie supprimée.");
            await LoadSessionsAsync();
        }, (UIElement)sender);
    }

    // ----- Action en cours : un bloc qui tourne à la place des boutons (Terminer, Supprimer) -----

    private bool _busy;

    private async Task RunBusyAsync(string title, Func<IProgress<string>, Task> work)
    {
        _busy = true;
        BusyTitle.Text = title;
        BusyStep.Text = "";
        BusyPanel.Visibility = Visibility.Visible;
        EndButton.Visibility = EndHint.Visibility = DeleteButton.Visibility = CardBlock.Visibility = Visibility.Collapsed;
        SessionCombo.IsEnabled = false;
        BusyRotate.BeginAnimation(RotateTransform.AngleProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        try
        {
            await work(new Progress<string>(step => BusyStep.Text = step));
        }
        finally
        {
            BusyRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            BusyPanel.Visibility = Visibility.Collapsed;
            EndButton.Visibility = EndHint.Visibility = DeleteButton.Visibility = Visibility.Visible;
            SessionCombo.IsEnabled = true;
            _busy = false;
        }
    }

    // ----- Confirmation dans la page (pas de fenêtre surgissante) -----

    private UIElement? _confirmAnchor;

    /// <summary>La question prend la place du bouton cliqué, au même endroit : pas de doute sur ce qu'on confirme.</summary>
    private void AskConfirm(string text, Func<Task> action, UIElement anchor)
    {
        HideConfirm();
        _pendingConfirm = action;
        _confirmAnchor = anchor;
        ConfirmText.Text = text;
        var panel = (Panel)VisualTreeHelper.GetParent(anchor);
        panel.Children.Remove(ConfirmPanel);
        panel.Children.Insert(panel.Children.IndexOf(anchor) + 1, ConfirmPanel);
        ConfirmPanel.Visibility = Visibility.Visible;
        anchor.Visibility = Visibility.Collapsed;
        // Pendant la question, le reste du bloc se cache : tout tient dans la fenêtre, sans défiler.
        EndHint.Visibility = Visibility.Collapsed;
        EndButton.Visibility = DeleteButton.Visibility = Visibility.Collapsed;
    }

    private void HideConfirm()
    {
        _pendingConfirm = null;
        ConfirmPanel.Visibility = Visibility.Collapsed;
        if (_confirmAnchor is not null) _confirmAnchor.Visibility = Visibility.Visible;
        EndHint.Visibility = EndButton.Visibility = DeleteButton.Visibility = Visibility.Visible;
        _confirmAnchor = null;
    }

    private void ConfirmYes_Click(object sender, RoutedEventArgs e)
    {
        var action = _pendingConfirm;
        HideConfirm();
        if (action is not null) Ui.Fire(_s, action);
    }

    private void ConfirmNo_Click(object sender, RoutedEventArgs e) => HideConfirm();
}
