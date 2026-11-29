using System.ComponentModel;
using System.IO;
using MkwOnline.Core;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MkwOnline.App.ViewModels;
using System.Windows.Threading;
using MkwOnline.App.Services;
using MkwOnline.Core.Game;
using MkwOnline.Core.Hosting;
using MkwOnline.Core.Networking;
using MkwOnline.Core.Relay;
using MkwOnline.Core.Storage;
using MkwOnline.Core.ZeroTier;
using Lang = MkwOnline.App.Theme.Lang;

namespace MkwOnline.App;

/// <summary>
/// Coquille : barre de titre, menu, barre d'état, messages brefs, et actualisation légère
/// de l'écran affiché toutes les 4 secondes (rien ne tourne quand la fenêtre est réduite).
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppServices _s = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _refreshing;

    public MainWindow(string? joinId = null)
    {
        InitializeComponent();
        FitToScreen();
        _s.PendingJoin = joinId;
        _launchJoinId = joinId;
        foreach (var page in Pages) page.Attach(_s);
        _s.MessagePosted += ShowToast;
        _s.StatusChanged += UpdateStatusBar;
        _timer.Tick += async (_, _) => await RefreshCurrentAsync();
        _toastTimer.Tick += (_, _) => { Toast.Visibility = Visibility.Collapsed; _toastTimer.Stop(); };
        _guardTimer.Tick += GuardTimer_Tick;
        _joinTimer.Tick += JoinTimer_Tick;
        Welcome.Finished += Welcome_Finished;
        _s.SetupRequested += ShowWelcome;
        var assembly = Assembly.GetExecutingAssembly();
        VersionText.Text = AppVersion.Label(assembly.GetName().Version?.ToString(3),
            assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildStamp")?.Value);
        VersionText.ToolTip = "Version de l'outil et heure de compilation : comparez-la entre deux PC.";
    }

    private IPage[] Pages => [JoinView, HostView, SettingsView];

    private IPage CurrentPage => (NavList.SelectedItem as ListBoxItem)?.Tag switch
    {
        "host" => HostView,
        "settings" => SettingsView,
        _ => JoinView,
    };

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (AppPaths.CheckWritable() is { } problem) _s.Post(problem, isError: true);
        try
        {
            _s.LoadCentralFromVault();
        }
        catch (Win32Exception)
        {
            _s.Post("Impossible de lire le token ZeroTier dans le coffre de Windows.", isError: true);
        }
        await _s.LoadRelayAsync();
        NavList.SelectedIndex = 0;
        UpdateStatusBar();
        // Ouvert par le bouton « Rejoindre » de Discord : la demande part tout de suite, avant la recherche du jeu.
        await TakePendingJoinAsync();
        // L'assistant s'affiche tout de suite : c'est lui qui cherche le jeu et vérifie ZeroTier.
        var firstRun = !_s.Settings.SetupDone;
        if (firstRun) ShowWelcome();
        else await Ui.RunAsync(_s, SettingsView.DetectIfMissingAsync);
        await RefreshCurrentAsync();
        _timer.Start();
        _joinTimer.Start();
        await CheckLeftOpenAsync();
        StartUpdates();
    }

    // ----- Demandes pour rejoindre : son, clignotement, pastille (même outil réduit) -----

    private readonly DispatcherTimer _joinTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly System.Media.SoundPlayer _chime = new(new MemoryStream(Chime.Wav()));
    private bool _watching;

    private async void JoinTimer_Tick(object? sender, EventArgs e)
    {
        if (_watching) return;
        _watching = true;
        try
        {
            await TakePendingJoinAsync();
            var local = await _s.Local.GetNetworksAsync();
            await WatchJoinedPartiesAsync(local);

            if (_s.Central is not { } central || _s.Settings.LastHostedNetworkId is not { } id || local.All(n => n.Id != id))
            {
                _s.Joins.Clear();
                _presence.Clear();
            }
            else
            {
                var members = await central.ListMembersAsync(id);
                var fresh = _s.Joins.Update(id, members, _s.NodeId, _s.Bans.Nodes);
                if (fresh.Count > 0) AlertJoin(fresh);
                await WatchPresenceAsync(id, members);
                // La carte Discord reste en vie même outil réduit (sinon le relais la retire au bout de 10 min).
                if (_s.HostedNetwork is { } hosted && hosted.Id == id) await _s.PublishPartyAsync(hosted, _s.HostedLobby);
            }
        }
        catch (ZeroTierException) { /* hors ligne un instant : on réessaie au prochain tour */ }
        finally
        {
            _watching = false;
            var count = _s.Joins.PendingCount;
            JoinBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            JoinBadgeText.Text = count > 9 ? "9+" : count.ToString();
        }
    }

    // ----- Côté joueur : partie terminée ou supprimée par l'hôte -----

    private readonly PartyWatch _partyWatch = new();
    private PartyLoss? _lost;

    /// <summary>Lien « Rejoindre » de Discord : au lancement, ou déposé par un 2e lancement.</summary>
    private async Task TakePendingJoinAsync()
    {
        try
        {
            if (File.Exists(App.PendingJoinFile))
            {
                _s.PendingJoin = MkwOnline.Core.Validation.NormalizeNetworkId(await File.ReadAllTextAsync(App.PendingJoinFile));
                File.Delete(App.PendingJoinFile);
            }
        }
        catch (IOException) { return; }
        if (_s.PendingJoin is not { } id) return;
        _s.PendingJoin = null;
        Journal.Write($"Lien Rejoindre traité : demande pour {id}.");
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        NavList.SelectedIndex = 0;
        await Ui.RunAsync(_s, () => JoinView.JoinFromLinkAsync(id));
    }

    private async Task WatchJoinedPartiesAsync(IReadOnlyList<ZtNetwork> local)
    {
        // Les parties rejointes par l'outil, sauf celle qu'on héberge soi-même.
        var hosted = _s.Central is not null ? _s.Settings.LastHostedNetworkId : null;
        var joined = local.Where(n => _s.Settings.OpenParties.Contains(n.Id) && n.Id != hosted);
        var loss = _partyWatch.Update(joined).FirstOrDefault();
        if (loss is null || _lost is not null) return;

        _lost = loss;
        var deleted = loss.Kind == PartyLossKind.Deleted;
        // ZeroTier dit seulement « accès refusé » : la vraie raison vient du relais, si l'hôte l'y a laissée.
        string? reason = null;
        if (!deleted && _s.Relay is { } relay)
        {
            try { reason = (await relay.ReadNoticesAsync(loss.NetworkId)).FirstOrDefault()?.Reason; }
            catch (RelayException) { /* message générique */ }
        }
        LostTitle.Text = deleted ? "La partie a été supprimée" : reason switch
        {
            "banned" => "Tu as été banni de la partie",
            "removed" => "L'hôte t'a retiré de la partie",
            "ended" => "La partie est terminée",
            _ => "Tu n'as plus accès à la partie",
        };
        LostText.Text = deleted
            ? $"L'hôte a supprimé « {loss.Name} ». Son code ne marche plus."
            : reason switch
            {
                "banned" => $"Tu ne peux plus rejoindre « {loss.Name} ».",
                "removed" => $"Tu peux redemander à entrer dans « {loss.Name} » : l'hôte décidera.",
                "ended" => $"L'hôte a terminé « {loss.Name} ». Il peut la reprendre plus tard.",
                _ => $"L'hôte a terminé « {loss.Name} », t'a retiré, ou t'a banni.",
            };
        LostIcon.Data = (System.Windows.Media.Geometry)FindResource(deleted ? "Ic.Trash" : "Ic.Stop");
        LostIconBg.SetResourceReference(Border.BackgroundProperty, deleted ? "BadSoft" : "WarnSoft");
        LostIcon.SetResourceReference(ForegroundProperty, deleted ? "Bad" : "Warn");
        LostLeaveText.Text = deleted ? "OK, quitter la partie" : "Quitter la partie";
        LostWait.Visibility = deleted || reason == "banned" ? Visibility.Collapsed : Visibility.Visible;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        LostOverlay.Visibility = Visibility.Visible;
    }

    private async void LostLeave_Click(object sender, RoutedEventArgs e)
    {
        LostOverlay.Visibility = Visibility.Collapsed;
        if (_lost is { } lost)
        {
            await Ui.RunAsync(_s, async () =>
            {
                await _s.LeavePartyAsync(lost.NetworkId);
                _s.DisableGameLan();
                _s.Post("Partie quittée.");
            });
        }
        _lost = null;
        await RefreshCurrentAsync();
    }

    /// <summary>On reste dans la partie : si l'hôte clique « Reprendre » et nous accepte, on revient.</summary>
    private void LostWait_Click(object sender, RoutedEventArgs e)
    {
        LostOverlay.Visibility = Visibility.Collapsed;
        _lost = null;
    }

    // ----- Arrivées, départs et retours des joueurs acceptés (d'après leur ping) -----

    private readonly PresenceWatch _presence = new();
    private readonly PingMeter _presencePings = new();

    private async Task WatchPresenceAsync(string networkId, IReadOnlyList<CentralMember> members)
    {
        var accepted = HostPolicy.Evaluate(members, _s.NodeId, _s.Bans.Nodes).Rows
            .Where(r => r.State == MemberState.Accepted && r.Member.IPv4 is not null)
            .Select(r => r.Member).ToList();
        var pings = await _presencePings.MeasureAsync(accepted.Select(m => m.IPv4!));
        var events = _presence.Update(networkId, accepted.Select(m => (m.NodeId, m.DisplayName, pings.GetValueOrDefault(m.IPv4!) is not null)));
        if (events.Count == 0) return;

        foreach (var e in events)
            Journal.Write(e.Change switch
            {
                PresenceChange.Left => $"Joueur parti : {e.Name} ({e.NodeId}).",
                PresenceChange.Back => $"Joueur revenu : {e.Name} ({e.NodeId}).",
                _ => $"Joueur arrivé : {e.Name} ({e.NodeId}).",
            });
        // Le son seulement pour un retour : c'est celui qu'on risquait de rater (il rentre sans redemander).
        if (events.Any(e => e.Change == PresenceChange.Back) && _s.Settings.JoinSound) _chime.Play();
        var last = events[^1];
        _s.Post(events.Count > 1
            ? $"{events.Count} joueurs ont bougé : {string.Join(", ", events.Select(e => e.Name))}."
            : last.Change switch
            {
                PresenceChange.Left => $"{last.Name} a quitté la partie.",
                PresenceChange.Back => $"{last.Name} est de retour dans la partie.",
                _ => $"{last.Name} est arrivé dans la partie.",
            });
        if (CurrentPage == HostView) _ = RefreshCurrentAsync();
    }

    private void AlertJoin(IReadOnlyList<CentralMember> fresh)
    {
        Journal.Write($"Demande d'entrée reçue : {string.Join(", ", fresh.Select(m => $"{m.DisplayName} ({m.NodeId})"))}.");
        if (_s.Settings.JoinSound) _chime.Play();
        _s.Post(fresh.Count == 1
            ? $"{fresh[0].DisplayName} veut rejoindre ta partie."
            : $"{fresh.Count} joueurs veulent rejoindre ta partie.");
        if (CurrentPage == HostView) _ = RefreshCurrentAsync();
    }

    // ----- Assistant du premier lancement -----

    private void ShowWelcome()
    {
        Welcome.Start(_s);
        Welcome.Visibility = Visibility.Visible;
    }

    private async void Welcome_Finished()
    {
        _s.Settings.SetupDone = true;
        _s.SaveSettings();
        Welcome.Visibility = Visibility.Collapsed;
        NavList.SelectedIndex = _s.Central is not null ? 1 : 0;
        await RefreshCurrentAsync();
    }

    private async void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var current = CurrentPage;
        foreach (var page in Pages)
            ((UIElement)page).Visibility = page == current ? Visibility.Visible : Visibility.Collapsed;
        await RefreshCurrentAsync();
    }

    private async Task RefreshCurrentAsync()
    {
        if (_refreshing || WindowState == WindowState.Minimized || !IsLoaded) return;
        _refreshing = true;
        try
        {
            await _s.RefreshStatusAsync();
            if (_s.LastStatus is not null || CurrentPage == SettingsView)
                await Ui.RunAsync(_s, CurrentPage.RefreshAsync);
        }
        finally
        {
            _refreshing = false;
        }
    }

    // ----- Barre d'état et messages -----

    private void UpdateStatusBar()
    {
        var zt = _s.LastStatus;
        SetLed(ZtLed, zt is null ? "Bad" : zt.Online ? "Ok" : "Warn");
        ZtText.Text = zt is null ? "ZeroTier indisponible" : zt.Online ? $"ZeroTier · {zt.NodeId}" : "ZeroTier hors ligne";
        ZtStatus.ToolTip = _s.StatusError ?? (zt is null ? null : $"ZeroTier {zt.Version}, Node ID {zt.NodeId}");

        var game = _s.Game;
        SetLed(GameLed, game is null ? "Warn" : "Ok");
        GameText.Text = game is null ? "Jeu à choisir" : "Jeu";
        GameStatus.ToolTip = game?.InstallDir ?? "Choisissez le dossier du jeu dans Réglages.";
        UpdateProfile();
    }

    // ----- Profil Discord (bas du menu) -----

    private string? _shownAvatar;

    private void UpdateProfile()
    {
        var me = _s.Me;
        ProfileName.Text = me?.Username ?? "Discord";
        ProfileState.Text = me is not null ? "Connecté" : _s.Relay is not null ? "Relais injoignable" : "Se connecter";
        SetLed(ProfileLed, me is not null ? "Ok" : _s.Relay is not null ? "Warn" : "Fg3");
        ProfileInitial.Text = me is null ? "" : Avatars.Initial(me.Username);
        ProfileLogo.Visibility = me is null ? Visibility.Visible : Visibility.Collapsed;

        var avatar = me is null ? null : MkwOnline.Core.Validation.DiscordAvatarUri(me.Avatar);
        if (avatar?.AbsoluteUri == _shownAvatar) return;
        _shownAvatar = avatar?.AbsoluteUri;
        ProfilePhoto.Visibility = Visibility.Collapsed;
        if (avatar is null) return;
        // Photo téléchargée en fond ; tant qu'elle n'est pas là (ou si elle échoue), l'initiale reste affichée.
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = avatar;
        image.DecodePixelWidth = 64;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        void Show() { if (_shownAvatar == avatar.AbsoluteUri) { ProfilePhoto.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill }; ProfilePhoto.Visibility = Visibility.Visible; } }
        if (image.IsDownloading) image.DownloadCompleted += (_, _) => Show();
        else Show();
    }

    private void Profile_Click(object sender, RoutedEventArgs e) => NavList.SelectedIndex = 2;

    private static void SetLed(Ellipse led, string toneKey) => led.SetResourceReference(Shape.FillProperty, toneKey);

    private void ShowToast(string text, bool isError)
    {
        ToastText.Text = text;
        Toast.SetResourceReference(Border.BackgroundProperty, isError ? "Bad" : "Fg");
        ToastText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "AccentFg" : "Bg");
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(isError ? 8 : 4);
        _toastTimer.Start();
    }

    // ----- Barre de titre -----

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // Une fenêtre sans cadre agrandie dépasse un peu de l'écran : on compense.
    private void Window_StateChanged(object? sender, EventArgs e)
        => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);

    // ----- Zoom d'un bloc, ratio 16:10 gardé (WindowZoom) -----

    private const int WmSizing = 0x0214;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    /// <summary>Taille de départ : celle de la dernière fois si elle tient, sinon la taille normale (réduite sur un petit écran).</summary>
    private void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        Width = WindowZoom.StartWidth(_s.Settings.WindowWidth, MinWidth, area.Width, area.Height);
        Height = Width / WindowZoom.Ratio;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(KeepRatioHook);
    }

    /// <summary>Pendant qu'on tire un bord ou un coin, Windows demande la taille : on la corrige pour garder le ratio.</summary>
    private IntPtr KeepRatioHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmSizing) return IntPtr.Zero;
        var r = System.Runtime.InteropServices.Marshal.PtrToStructure<Rect>(lParam);
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var fixedRect = WindowZoom.KeepRatio((WindowZoom.Edge)wParam.ToInt32(), r.Left, r.Top, r.Right, r.Bottom, (int)Math.Ceiling(MinWidth * dpi));
        r.Left = fixedRect.Left; r.Top = fixedRect.Top; r.Right = fixedRect.Right; r.Bottom = fixedRect.Bottom;
        System.Runtime.InteropServices.Marshal.StructureToPtr(r, lParam, false);
        handled = true;
        return 1;
    }

    /// <summary>La zone de la barre de titre (pour déplacer la fenêtre) grandit avec le zoom.</summary>
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome && Canvas.ActualHeight > 0)
            chrome.CaptionHeight = 40 * Zoom.ActualHeight / Canvas.ActualHeight;
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        // La largeur a été notée à la fermeture (Window_Closing) : ici, la fenêtre est fermée et Windows ne la donne plus.
        if (_widthAtClose is { } w) _s.Settings.WindowWidth = w;
        _s.SaveSettings();
        _timer.Stop();
        _guardTimer.Stop();
        _joinTimer.Stop();
        _chime.Dispose();
        _updateTimer.Stop();
        _updates.Dispose();
        _s.Dispose();
    }

    // ----- Personne ne reste connecté sans le savoir (ConnectionGuard) -----

    private readonly DispatcherTimer _guardTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _closeConfirmed;
    private bool _guardForClosing;
    private bool _gameSeenRunning;

    /// <summary>Largeur notée juste avant la fermeture, tant que Windows la connaît encore (même fenêtre réduite).</summary>
    private double? _widthAtClose;

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closeConfirmed)
        {
            _widthAtClose = WindowZoom.WidthToRemember(WindowState == WindowState.Normal, ActualWidth, RestoreBounds.Width);
            return;
        }
        e.Cancel = true;
        _ = AskBeforeCloseAsync();
    }

    /// <summary>Partie rejointe par le bouton « Rejoindre » au lancement : jamais de question « couper ? » pour elle.</summary>
    private readonly string? _launchJoinId;

    private async Task AskBeforeCloseAsync()
    {
        IReadOnlyList<ZtNetwork> ask = [];
        try { ask = await OpenPartiesToAskAsync(joiningNow: null); }
        catch (ZeroTierException) { /* ZeroTier arrêté : rien d'ouvert */ }
        if (ask.Count == 0) CloseNow();
        else ShowGuard(ask, forClosing: true);
    }

    /// <summary>Au démarrage : une connexion est restée ouverte (plantage, PC éteint, « Garder »…).</summary>
    private async Task CheckLeftOpenAsync()
    {
        if (_s.LastStatus is null) return;
        IReadOnlyList<ZtNetwork> ask = [];
        try { ask = await OpenPartiesToAskAsync(_launchJoinId); }
        catch (ZeroTierException) { return; }
        if (ask.Count > 0) ShowGuard(ask, forClosing: false);
    }

    /// <summary>
    /// Parties encore rejointes : celles où ce PC n'a jamais été accepté (ou disparues) sont quittées sans rien demander ;
    /// on ne pose la question que pour une vraie connexion.
    /// </summary>
    private async Task<IReadOnlyList<ZtNetwork>> OpenPartiesToAskAsync(string? joiningNow)
    {
        var (ask, leaveQuietly) = ConnectionGuard.Sort(await _s.GetOpenPartiesAsync(), joiningNow);
        foreach (var net in leaveQuietly)
        {
            Journal.Write($"Partie {net.Id} quittée sans question (état ZeroTier : {net.Status}).");
            await _s.LeavePartyAsync(net.Id);
        }
        return ask;
    }

    private void ShowGuard(IReadOnlyList<ZtNetwork> open, bool forClosing)
    {
        _guardForClosing = forClosing;
        var names = string.Join(", ", open.Select(n => $"« {(n.Name.Length > 0 ? n.Name : n.Id)} »"));
        GuardTitle.Text = forClosing ? "Tu es encore connecté" : "Une connexion est restée ouverte";
        GuardText.Text = forClosing
            ? $"Partie : {names}. Si tu as fini de jouer, coupe la connexion."
            : $"Ce PC est encore connecté à {names} depuis la dernière fois.";
        GuardKeepText.Text = forClosing ? "Garder, je joue encore" : "Garder la connexion";
        GuardKeepHint.Visibility = forClosing ? Visibility.Visible : Visibility.Collapsed;
        GuardCancel.Visibility = forClosing ? Visibility.Visible : Visibility.Collapsed;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        GuardOverlay.Visibility = Visibility.Visible;
    }

    private async void GuardCut_Click(object sender, RoutedEventArgs e)
    {
        GuardOverlay.Visibility = Visibility.Collapsed;
        await Ui.RunAsync(_s, _s.DisconnectAllAsync);
        _guardTimer.Stop();
        if (_guardForClosing) CloseNow();
        else
        {
            _s.Post("Connexion coupée.");
            await RefreshCurrentAsync();
        }
    }

    private void GuardKeep_Click(object sender, RoutedEventArgs e)
    {
        GuardOverlay.Visibility = Visibility.Collapsed;
        if (!_guardForClosing) return;
        // « Je joue encore » : l'outil se range dans la barre des tâches et surveille le jeu.
        _gameSeenRunning = GameInstall.IsRunning();
        _guardTimer.Start();
        WindowState = WindowState.Minimized;
    }

    private void GuardCancel_Click(object sender, RoutedEventArgs e) => GuardOverlay.Visibility = Visibility.Collapsed;

    private async void GuardTimer_Tick(object? sender, EventArgs e)
    {
        var running = GameInstall.IsRunning();
        if (running) _gameSeenRunning = true;
        if (!ConnectionGuard.ShouldCutAfterGame(_gameSeenRunning, running)) return;
        _guardTimer.Stop();
        await Ui.RunAsync(_s, _s.DisconnectAllAsync);
        CloseNow();
    }

    private void CloseNow()
    {
        _closeConfirmed = true;
        Close();
    }

    // ----- Mises à jour (Releases GitHub, signées) -----

    private readonly UpdateService _updates = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _autoInstalling;

    private void StartUpdates()
    {
        _updates.Changed += () => Dispatcher.Invoke(ShowUpdate);
        _updates.RestartRequested += () => Dispatcher.Invoke(CloseNow);
        _updateTimer.Tick += UpdateTimer_Tick;
        _updates.Start();
        _updateTimer.Start();
        // Juste après une mise à jour : on dit ce qui a changé, une seule fois.
        if (WhatsNew.Take() is { } news)
            { var notes = MkwOnline.Core.Updates.ReleaseNotes.ForLanguage(news.Notes, Lang.Current); _s.Post(notes.Length > 0 ? Lang.F("Update.Done.Notes", news.Version, notes) : Lang.F("Update.Done", news.Version)); }
    }

    private void ShowUpdate()
    {
        var m = _updates.Available;
        UpdateBox.Visibility = _updates.State is UpdateState.Downloading or UpdateState.Ready or UpdateState.Installing && m is not null
            ? Visibility.Visible : Visibility.Collapsed;
        if (m is null) return;
        UpdateText.Text = _updates.State switch
        {
            UpdateState.Downloading => Lang.F("Update.Downloading", m.Version, (int)Math.Round(_updates.Progress * 100)),
            UpdateState.Installing => Lang.F("Update.Installing", m.Version),
            _ => Lang.F("Update.Ready", m.Version),
        };
        UpdateButton.Visibility = _updates.State == UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
        var tip = MkwOnline.Core.Updates.ReleaseNotes.ForLanguage(m.Notes, Lang.Current); UpdateBox.ToolTip = tip.Length > 0 ? tip : null;
    }

    private void UpdateRestart_Click(object sender, RoutedEventArgs e) => InstallUpdate();

    private void InstallUpdate()
    {
        try { _updates.InstallAndRestart(); }
        catch (MkwOnline.Core.Updates.UpdateException ex) { _s.Post(ex.Message, isError: true); }
    }

    /// <summary>
    /// Toutes les 15 s, si une version est prête : installation toute seule, mais seulement « hors partie »
    /// (aucune partie ouverte sur ce PC, jeu fermé, aucune fenêtre de l'outil en attente d'une réponse).
    /// </summary>
    private async void UpdateTimer_Tick(object? sender, EventArgs e)
    {
        if (_updates.State != UpdateState.Ready || _autoInstalling) return;
        if (Welcome.Visibility == Visibility.Visible || GuardOverlay.Visibility == Visibility.Visible || LostOverlay.Visibility == Visibility.Visible) return;
        if (GameInstall.IsRunning()) return;
        _autoInstalling = true;
        try
        {
            IReadOnlyList<ZtNetwork> open;
            try { open = await _s.GetOpenPartiesAsync(); }
            catch (ZeroTierException) { return; } // état inconnu : on attend
            if (open.Count > 0) return;
            Journal.Write("Mise à jour : aucune partie ouverte et jeu fermé, installation automatique.");
            InstallUpdate();
        }
        finally { _autoInstalling = false; }
    }
}
