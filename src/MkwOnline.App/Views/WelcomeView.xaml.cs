using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MkwOnline.App.Services;
using Lang = MkwOnline.App.Theme.Lang;
using MkwOnline.Core;
using MkwOnline.App.ViewModels;
using MkwOnline.Core.Game;
using MkwOnline.Core.ZeroTier;
using Validation = MkwOnline.Core.Validation;

namespace MkwOnline.App.Views;

/// <summary>
/// Assistant du premier lancement, en 6 étapes : Langue → Discord (ou un pseudo) → ZeroTier → Pare-feu → Jeu → Prêt.
/// L'étape ZeroTier a deux pages : installer (tout le monde), puis le token pour héberger (facultatif).
/// Chaque étape peut être passée : tout se règle aussi plus tard dans Réglages.
/// </summary>
public partial class WelcomeView : UserControl
{
    private AppServices _s = null!;
    private int _step;
    private bool _installing;

    /// <summary>L'assistant est terminé (bouton « C'est parti »).</summary>
    public event Action? Finished;

    public WelcomeView()
    {
        InitializeComponent();
        BuildStepper();
        // Langue changée (étape 0 ou Réglages) : les textes posés par le code suivent tout de suite.
        Lang.Changed += () => { if (_s is not null && IsVisible) { ShowDiscord(); Show(_step); } };
    }

    // ----- 0. Langue -----

    /// <summary>Une case par langue, écrite dans sa langue ; un clic l'applique tout de suite et l'enregistre.</summary>
    private void ShowLanguages()
    {
        if (LanguageChoices.Children.Count == 0)
            foreach (var code in UiLang.All)
            {
                var choice = new RadioButton { Content = UiLang.NativeName(code), Tag = code, GroupName = "UiLang", Margin = new Thickness(0, 0, 8, 8), Style = (Style)FindResource("Seg") };
                choice.Checked += (_, _) =>
                {
                    _s.Settings.Language = code;
                    _s.SaveSettings();
                    Lang.Apply(Application.Current, code);
                };
                LanguageChoices.Children.Add(choice);
            }
        foreach (RadioButton choice in LanguageChoices.Children) choice.IsChecked = (string)choice.Tag == Lang.Current;
    }

    // Pages, dans l'ordre : les deux pages ZeroTier (installer, token) partagent la même pastille d'étape.
    private const int PageLang = 0, PageDiscord = 1, PageZtInstall = 2, PageToken = 3, PageFw = 4, PageGameIdx = 5, PageEnd = 6;
    private FrameworkElement[] Pages => [PageLanguage, PagePseudo, PageZt, PageZtToken, PageFirewall, PageGame, PageReady];

    /// <summary>Pastille d'étape (en haut) de chaque page.</summary>
    private static readonly int[] StepOfPage = [0, 1, 2, 2, 3, 4, 5];

    // ----- Pastilles d'étapes : rond numéroté (coché une fois passé) + nom, reliés par un trait -----

    /// <summary>Clés des noms d'étapes (traduits) ; Discord et ZeroTier sont des noms propres.</summary>
    private static readonly string[] StepKeys = ["Step.Language", "Step.Discord", "Step.ZeroTier", "Step.Firewall", "Step.Game", "Step.Ready"];
    private readonly Border[] _dots = new Border[6];
    private readonly TextBlock[] _numbers = new TextBlock[6];
    private readonly MkwOnline.App.Theme.Icon[] _checks = new MkwOnline.App.Theme.Icon[6];
    private readonly TextBlock[] _labels = new TextBlock[6];
    private readonly Border[] _links = new Border[5];
    private readonly bool[] _logoDot = new bool[6];

    private void BuildStepper()
    {
        for (var i = 0; i < StepKeys.Length; i++)
        {
            Stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (i < StepKeys.Length - 1) Stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        for (var i = 0; i < StepKeys.Length; i++)
        {
            _numbers[i] = new TextBlock { Text = (i + 1).ToString(), FontSize = 13, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _checks[i] = new MkwOnline.App.Theme.Icon { Data = (System.Windows.Media.Geometry)FindResource("Ic.Check"), Size = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            // Discord et ZeroTier : leur logo officiel à la place du numéro, visible à toutes les étapes.
            var logo = i switch { 1 => "Logo.Discord.Tile", 2 => "Logo.ZeroTier.Tile", _ => null };
            _dots[i] = logo is null
                ? new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1.5), Child = new Grid { Children = { _numbers[i], _checks[i] } } }
                : new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), Padding = new Thickness(2),
                               Child = new Image { Source = (System.Windows.Media.ImageSource)FindResource(logo) } };
            _logoDot[i] = logo is not null;
            _labels[i] = new TextBlock { Text = Lang.T(StepKeys[i]), FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var step = new StackPanel { Orientation = Orientation.Horizontal, Children = { _dots[i], _labels[i] } };
            Grid.SetColumn(step, i * 2);
            Stepper.Children.Add(step);
            if (i < StepKeys.Length - 1)
            {
                _links[i] = new Border { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(_links[i], i * 2 + 1);
                Stepper.Children.Add(_links[i]);
            }
        }
    }

    private void ShowStepper(int current)
    {
        for (var i = 0; i < _dots.Length; i++)
        {
            var done = i < current;
            var now = i == current;
            _labels[i].Text = Lang.T(StepKeys[i]);
            _labels[i].SetResourceReference(TextBlock.ForegroundProperty, now ? "Fg" : done ? "Fg2" : "Fg3");
            if (i < _links.Length) _links[i].SetResourceReference(Border.BackgroundProperty, i < current ? "Accent" : "Line2");
            if (_logoDot[i])
            {
                // Logo : un anneau bleu autour quand c'est l'étape en cours, rien sinon.
                _dots[i].Background = System.Windows.Media.Brushes.Transparent;
                if (now) _dots[i].SetResourceReference(Border.BorderBrushProperty, "Accent");
                else _dots[i].BorderBrush = System.Windows.Media.Brushes.Transparent;
                continue;
            }
            _dots[i].SetResourceReference(Border.BackgroundProperty, now ? "Accent" : done ? "AccentSoft" : "Surface");
            _dots[i].SetResourceReference(Border.BorderBrushProperty, now || done ? "Accent" : "Line2");
            _numbers[i].Visibility = done ? Visibility.Collapsed : Visibility.Visible;
            _checks[i].Visibility = done ? Visibility.Visible : Visibility.Collapsed;
            _numbers[i].SetResourceReference(TextBlock.ForegroundProperty, now ? "AccentFg" : "Fg3");
            _checks[i].SetResourceReference(ForegroundProperty, "Accent");
            _labels[i].SetResourceReference(TextBlock.ForegroundProperty, now ? "Fg" : done ? "Fg2" : "Fg3");
            if (i < _links.Length) _links[i].SetResourceReference(Border.BackgroundProperty, i < current ? "Accent" : "Line2");
        }
    }

    public void Start(AppServices services)
    {
        _s = services;
        PseudoBox.Text = _s.Settings.PlayerName ?? "";
        ShowDiscord();
        Show(0);
    }

    // ----- 1. Discord -----

    private void ShowDiscord()
    {
        var me = _s.Me;
        DiscordButton.Visibility = me is null ? Visibility.Visible : Visibility.Collapsed;
        DiscordDone.Visibility = me is null ? Visibility.Collapsed : Visibility.Visible;
        // Connecté : le pseudo Discord suffit, pas de champ pseudo. Sinon, « Continuer sans Discord » le montre
        // (ouvert d'office si un pseudo a déjà été choisi sans Discord).
        var showPseudo = me is null && (_noDiscord || !string.IsNullOrEmpty(_s.Settings.PlayerName));
        NoDiscordPanel.Visibility = showPseudo ? Visibility.Visible : Visibility.Collapsed;
        NoDiscordLink.Visibility = me is null && !showPseudo ? Visibility.Visible : Visibility.Collapsed;
        if (me is null) return;
        DiscordName.Text = Lang.F("Welcome.Discord.Connected", me.Username);
        DiscordInitial.Text = Avatars.Initial(me.Username);
        DiscordState.Text = Lang.T("Welcome.Discord.Shown");
        if (MkwOnline.Core.Validation.DiscordAvatarUri(me.Avatar) is { } uri)
        {
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.DecodePixelWidth = 64;
            image.EndInit();
            void Show() { DiscordPhoto.Fill = new System.Windows.Media.ImageBrush(image) { Stretch = System.Windows.Media.Stretch.UniformToFill }; DiscordPhoto.Visibility = Visibility.Visible; }
            if (image.IsDownloading) image.DownloadCompleted += (_, _) => Show();
            else Show();
        }
    }

    /// <summary>« Continuer sans Discord » : le champ pseudo et ce qu'on perd sans Discord.</summary>
    private bool _noDiscord;

    private void NoDiscord_Click(object sender, RoutedEventArgs e)
    {
        _noDiscord = true;
        ShowDiscord();
        PseudoBox.Focus();
    }

    private void Discord_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        DiscordButton.IsEnabled = false;
        DiscordState.Text = Lang.T("Welcome.Discord.Browser");
        try
        {
            await _s.SignInAsync(_s.Settings.EffectiveRelayUrl);
            // Le pseudo Discord devient le pseudo de l'outil (on peut le changer plus tard dans Réglages).
            if (Validation.CleanPlayerName(_s.Me?.Username) is { } name) PseudoBox.Text = name;
        }
        catch (MkwOnline.Core.Relay.RelayException ex)
        {
            DiscordState.Text = ex.Message;
            throw;
        }
        finally
        {
            DiscordButton.IsEnabled = true;
            ShowDiscord();
        }
    });

    /// <summary>Affiche une page (<paramref name="page"/> : index dans <see cref="Pages"/>).</summary>
    private void Show(int page)
    {
        _step = page;
        for (var i = 0; i < Pages.Length; i++)
            Pages[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
        ShowStepper(StepOfPage[page]);
        BackButton.Visibility = page == PageLang ? Visibility.Hidden : Visibility.Visible;
        ShowNextText();

        switch (page)
        {
            case PageLang: ShowLanguages(); break;
            case PageDiscord: if (_s.Me is null) DiscordButton.Focus(); else NextButton.Focus(); break;
            case PageZtInstall: Ui.Fire(_s, RefreshZeroTierAsync); break;
            case PageToken: TokenState.Text = ""; ShowToken(_s.Central is not null); break;
            case PageFw: Ui.Fire(_s, ShowPingAsync); break;
            case PageGameIdx: ShowGame(); if (_s.Game is null) Ui.Fire(_s, DetectAsync); break;
            case PageEnd: ShowSummary(); break;
        }
    }

    /// <summary>« Suivant », sauf : « Passer » sur la page du token tant qu'il n'y en a pas, « C'est parti » à la fin.</summary>
    private void ShowNextText()
        => NextText.Text = Lang.T(_step switch { PageToken when _s.Central is null => "Welcome.Skip", PageEnd => "Welcome.Go", _ => "Welcome.34" });

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step == PageDiscord) SavePseudo();
        if (_step == Pages.Length - 1)
        {
            Finished?.Invoke();
            return;
        }
        Show(_step + 1);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step > 0) Show(_step - 1);
    }

    // ----- 1. Pseudo -----

    private void SavePseudo()
    {
        var name = Validation.CleanPlayerName(PseudoBox.Text);
        if (name == _s.Settings.PlayerName) return;
        _s.Settings.PlayerName = name;
        _s.SaveSettings();
    }

    // ----- 2. ZeroTier -----

    private async Task RefreshZeroTierAsync()
    {
        await _s.RefreshStatusAsync();
        var ready = _s.LastStatus is not null;
        var installed = ZeroTierLocal.IsInstalled;
        ZtState.Text = ready ? Lang.F("Welcome.Zt.Ready", _s.NodeId) : Lang.T(installed ? "Welcome.Zt.Starting" : "Welcome.Zt.Missing");
        ZtPill.Tag = ready ? Tone.Ok : Tone.Warn;
        ZtCheck.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.Visibility = ready || _installing ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Install_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        _installing = true;
        InstallButton.Visibility = Visibility.Collapsed;
        try
        {
            await ZeroTierInstaller.InstallAsync(new Progress<string>(text => InstallProgress.Text = text));
            // Le service démarre en quelques secondes : on attend qu'il réponde (30 s au plus).
            for (var i = 0; i < 15 && _s.LastStatus is null; i++)
            {
                await Task.Delay(2000);
                await _s.RefreshStatusAsync();
            }
            InstallProgress.Text = _s.LastStatus is null
                ? Lang.T("Welcome.Zt.InstalledNotReady")
                : Lang.T("Welcome.Zt.InstalledReady");
        }
        catch (ZeroTierException ex)
        {
            InstallProgress.Text = ex.Message;
            throw;
        }
        finally
        {
            _installing = false;
            await RefreshZeroTierAsync();
        }
    });

    private bool _pingAllowed;

    private async Task ShowPingAsync()
    {
        var allowed = await Task.Run(MkwOnline.Core.Networking.PingFirewall.IsAllowed);
        _pingAllowed = allowed;
        PingBars.Bars = allowed ? 4 : 0;
        PingState.Text = Lang.T(allowed ? "Welcome.Ping.Allowed" : "Welcome.16");
        PingPill.Tag = allowed ? Tone.Ok : Tone.Warn;
        PingButton.Visibility = allowed ? Visibility.Collapsed : Visibility.Visible;
        PingHint.Text = Lang.T(allowed ? "Welcome.Ping.Ok" : "Welcome.18");
    }

    private void AllowPing_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        await MkwOnline.Core.Networking.PingFirewall.AllowAsync();
        await ShowPingAsync();
    });

    // ----- 3. Jeu -----

    private void ShowGame()
    {
        GameBox.Text = _s.Settings.GameFolder ?? "";
        GameState.Text = Lang.T(_s.Game is null ? "Welcome.Game.NotFound" : "Welcome.Game.Found");
        GamePill.Tag = _s.Game is null ? Tone.Warn : Tone.Ok;
    }

    private async Task DetectAsync()
    {
        GameState.Text = Lang.T("Welcome.Game.Searching");
        var found = await Task.Run(() => GameInstall.Detect(TimeSpan.FromSeconds(10)));
        if (found is not null) SetGameFolder(found);
        else ShowGame();
    }

    private void Detect_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, DetectAsync);

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Lang.T("Welcome.Game.Dialog") };
        if (dialog.ShowDialog() == true) SetGameFolder(dialog.FolderName);
    }

    private void SetGameFolder(string folder)
    {
        if (GameInstall.FromFolder(folder) is null)
        {
            _s.Post(Lang.T("Welcome.Game.NoExe"), isError: true);
            return;
        }
        _s.Settings.GameFolder = folder;
        _s.SaveSettings();
        ShowGame();
    }

    // ----- 2 bis. ZeroTier : token pour héberger -----

    /// <summary>Page du compte ZeroTier, où se crée le token (après le choix « Legacy » si on n'est pas connecté).</summary>
    private const string ZeroTierAccountPage = "https://my.zerotier.com/account";

    /// <summary>Token enregistré : pastille verte avec un check. Sinon : les 4 pas sur le site et le champ.</summary>
    private void ShowToken(bool saved)
    {
        TokenDone.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        TokenForm.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
        TokenDoneText.Text = Lang.T("Welcome.Token.Saved").TrimEnd('.');
        BuildTokenSteps();
    }

    /// <summary>
    /// Les 4 pas sur le site ZeroTier, numérotés. Dans les textes, [Bouton] devient un bouton dessiné comme sur le site, <Onglet> un onglet sombre du site
    /// (pour le reconnaître d'un coup d'œil) et {texte} s'affiche en orange (mise en garde).
    /// </summary>
    private void BuildTokenSteps()
    {
        TokenSteps.Children.Clear();
        for (var i = 1; i <= 4; i++)
        {
            var number = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0),
                Child = new TextBlock { Text = i.ToString(), FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            number.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            ((TextBlock)number.Child).SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var text = new TextBlock { FontSize = 14, LineHeight = 25, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            AddRichText(text, Lang.T($"Welcome.Tok.{i}"));
            DockPanel.SetDock(number, Dock.Left);
            TokenSteps.Children.Add(new DockPanel { Margin = new Thickness(0, i == 1 ? 0 : 8, 0, 0), Children = { number, text } });
        }
    }

    private static void AddRichText(TextBlock target, string source)
    {
        var i = 0;
        while (i < source.Length)
        {
            var open = source.IndexOfAny(['[', '<', '{'], i);
            if (open < 0) { target.Inlines.Add(new System.Windows.Documents.Run(source[i..])); break; }
            var close = source.IndexOf(source[open] switch { '[' => ']', '<' => '>', _ => '}' }, open + 1);
            if (close < 0) { target.Inlines.Add(new System.Windows.Documents.Run(source[i..])); break; }
            if (open > i) target.Inlines.Add(new System.Windows.Documents.Run(source[i..open]));
            var inner = source[(open + 1)..close];
            if (source[open] == '[') target.Inlines.Add(SiteButton(inner));
            else if (source[open] == '<') target.Inlines.Add(SiteButton(inner, tab: true));
            else
            {
                var warn = new System.Windows.Documents.Run(inner) { FontWeight = FontWeights.SemiBold };
                warn.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Warn");
                target.Inlines.Add(warn);
            }
            i = close + 1;
        }
    }

    /// <summary>Un bouton du site ZeroTier, redessiné : gris clair, bordure, texte foncé en gras.</summary>
    private static System.Windows.Documents.InlineUIContainer SiteButton(string label, bool tab = false)
    {
        static System.Windows.Media.SolidColorBrush Rgb(byte r, byte g, byte b) => new(System.Windows.Media.Color.FromRgb(r, g, b));
        return new(new Border
        {
            // Bouton du site : gris clair, bordure grise. Onglet du site (<Account>) : sombre, texte blanc.
            Background = tab ? Rgb(0x22, 0x22, 0x22) : Rgb(0xEF, 0xEF, 0xEF),
            BorderBrush = tab ? Rgb(0x22, 0x22, 0x22) : Rgb(0x8B, 0x8F, 0x96),
            BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 2, 8, 3),
            // Bas du bouton un peu sous la ligne : son texte tombe sur la même ligne de base que la phrase.
            Margin = new Thickness(2, 0, 2, -8),
            // Arial laisse plus de place au-dessus des lettres qu'en dessous : 1 px de plus en bas qu'en haut, pour que le texte soit centré.
            Child = new TextBlock
            {
                Text = label, FontSize = 12.5, FontWeight = FontWeights.Bold,
                Foreground = tab ? System.Windows.Media.Brushes.White : Rgb(0x11, 0x11, 0x11),
                FontFamily = new System.Windows.Media.FontFamily("Arial"),
                // Son propre interligne : sinon il prend celui de la phrase (25) et le bouton grandit.
                LineHeight = 14, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            },
        }) { BaselineAlignment = BaselineAlignment.Baseline };
    }

    private void ReplaceToken_Click(object sender, RoutedEventArgs e)
    {
        ShowToken(false);
        TokenBox.Focus();
    }

    private void OpenZeroTier_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(ZeroTierAccountPage) { UseShellExecute = true });

    private void SaveToken_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        TokenState.Text = Lang.T("Welcome.Token.Checking");
        try
        {
            await _s.SaveCentralKeyAsync(TokenBox.Password);
        }
        catch (Exception ex) when (ex is ZeroTierException or ArgumentException)
        {
            TokenState.Text = ex.Message;
            throw;
        }
        TokenBox.Clear();
        TokenState.Text = "";
        ShowToken(true);
        ShowNextText();
    });

    // ----- 5. Prêt -----

    private void ShowSummary()
    {
        var lines = new[]
        {
            Lang.F("Sum.Discord", _s.Me is { } me ? Lang.F("Sum.Connected", me.Username) : Lang.T("Sum.NotConnected")),
            Lang.F("Sum.Pseudo", _s.Settings.PlayerName ?? Lang.T("Sum.NoPseudo")),
            Lang.F("Sum.ZeroTier", Lang.T(_s.LastStatus is not null ? "Sum.Ready" : "Sum.ToInstall")),
            Lang.F("Sum.Firewall", Lang.T(_pingAllowed ? "Sum.FwOk" : "Sum.FwNo")),
            Lang.F("Sum.Game", Lang.T(_s.Game is not null ? "Sum.Found" : "Sum.ToChoose")),
            Lang.F("Sum.Host", Lang.T(_s.Central is not null ? "Sum.HostYes" : "Sum.HostNo")),
        };
        Summary.Text = string.Join("\n", lines);
    }
}
