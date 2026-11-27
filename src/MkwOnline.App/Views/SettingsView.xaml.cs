using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using MkwOnline.App.Services;
using MkwOnline.App.ViewModels;
using Validation = MkwOnline.Core.Validation;
using MkwOnline.Core.Game;
using MkwOnline.Core.Networking;
using MkwOnline.Core.Storage;

namespace MkwOnline.App.Views;

/// <summary>Écran « Réglages » : pseudo, dossier du jeu, mod, carte réseau, token ZeroTier.</summary>
public partial class SettingsView : UserControl, IPage
{
    private const string NoMod = "Aucun mod";

    private AppServices _s = null!;
    private bool _filling;

    public SettingsView() => InitializeComponent();

    public void Attach(AppServices services) => _s = services;

    // ----- Langue du logiciel -----

    private bool _fillingLanguages;

    private void ShowLanguages()
    {
        _fillingLanguages = true;
        if (LanguageCombo.Items.Count == 0)
            foreach (var code in MkwOnline.Core.UiLang.All)
                LanguageCombo.Items.Add(new ComboBoxItem { Content = MkwOnline.Core.UiLang.NativeName(code), Tag = code });
        LanguageCombo.SelectedItem = LanguageCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == MkwOnline.App.Theme.Lang.Current);
        _fillingLanguages = false;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingLanguages || LanguageCombo.SelectedItem is not ComboBoxItem { Tag: string code }) return;
        _s.Settings.Language = code;
        _s.SaveSettings();
        MkwOnline.App.Theme.Lang.Apply(Application.Current, code);
    }

    public async Task RefreshAsync()
    {
        ShowLanguages();
        Fill();
        if (_pingAllowed is null) await ShowPingRuleAsync(); // une seule fois : pas de netsh toutes les 4 s
    }

    /// <summary>Au premier lancement, cherche le jeu tout seul s'il n'est pas encore réglé.</summary>
    public async Task DetectIfMissingAsync()
    {
        if (_s.Game is not null) return;
        await DetectAsync();
    }

    private void Fill()
    {
        _filling = true;
        try
        {
            if (!PlayerNameBox.IsKeyboardFocused) PlayerNameBox.Text = _s.Settings.PlayerName ?? "";
            var bans = _s.Bans.Entries;
            BanItems.ItemsSource = bans;
            NoBansText.Visibility = bans.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SoundOn.IsChecked = _s.Settings.JoinSound;
            DiscordState.Text = _s.Me is { } me ? $"Connecté : {me.Username}" : _s.RelayError ?? "Pas connecté";
            DiscordButton.Content = _s.Me is null ? "Se connecter avec Discord" : "Se déconnecter";
            if (!RelayBox.IsKeyboardFocused && RelayBox.Text.Length == 0) RelayBox.Text = _s.Settings.EffectiveRelayUrl;
            SoundOff.IsChecked = !_s.Settings.JoinSound;

            var game = _s.Game;
            GameFolderBox.Text = _s.Settings.GameFolder ?? "";
            GameFolderStatus.Text = game is null ? "Jeu introuvable : choisissez le dossier qui contient mkw.exe" : "Jeu trouvé";
            GameFolderPill.Tag = game is null ? Tone.Warn : Tone.Ok;

            var mods = new List<string> { NoMod };
            if (game is not null) mods.AddRange(game.ListMods());
            ModCombo.ItemsSource = mods;
            ModCombo.SelectedItem = mods.FirstOrDefault(m => m == _s.Settings.ModName) ?? NoMod;

            var choices = new List<AdapterChoice> { new(AppSettings.AutoAdapter, "Automatique (ZeroTier de la partie)") };
            choices.AddRange(NetworkAdapters.List().Select(a => new AdapterChoice(a.Id, a.Display)));
            AdapterCombo.ItemsSource = choices;
            AdapterCombo.SelectedItem = choices.FirstOrDefault(c => c.Id == _s.Settings.AdapterId) ?? choices[0];

            KeyStatus.Text = _s.Central is null ? "Aucun token enregistré" : "Enregistré, chiffré par Windows";
            DeleteKeyButton.Visibility = _s.Central is null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _filling = false;
        }
    }

    private void RunSetup_Click(object sender, RoutedEventArgs e) => _s.RequestSetup();

    private void Discord_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (_s.Me is not null)
        {
            _s.SignOut();
            _s.Post("Déconnecté de Discord.");
            Fill();
            return;
        }
        DiscordButton.IsEnabled = false;
        DiscordState.Text = "Termine la connexion dans ton navigateur…";
        try
        {
            await _s.SignInAsync(RelayBox.Text);
            _s.Post($"Connecté à Discord : {_s.Me?.Username}.");
        }
        catch (MkwOnline.Core.Relay.RelayException ex)
        {
            _s.Post(ex.Message, isError: true);
        }
        finally
        {
            DiscordButton.IsEnabled = true;
            Fill();
        }
    });

    private bool? _pingAllowed;

    private async Task ShowPingRuleAsync()
    {
        _pingAllowed = await Task.Run(PingFirewall.IsAllowed);
        PingRuleState.Text = _pingAllowed == true ? "Autorisé : les joueurs te rejoignent dans le jeu" : "Bloqué par Windows : les joueurs ne peuvent pas te rejoindre";
        PingRuleBars.Bars = _pingAllowed == true ? 4 : 0;
        PingRuleButton.Content = _pingAllowed == true ? "Retirer" : "Autoriser (nécessaire)";
    }

    private void PingRule_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, async () =>
    {
        if (_pingAllowed == true) await PingFirewall.RemoveAsync();
        else await PingFirewall.AllowAsync();
        await ShowPingRuleAsync();
        _s.Post(_pingAllowed == true ? "Jeu et ping autorisés entre joueurs." : "Règles du pare-feu retirées : les joueurs ne pourront plus te rejoindre.");
    });

    private void Unban_Click(object sender, RoutedEventArgs e)
    {
        var node = (string)((Button)sender).Tag;
        var name = _s.Bans.Entries.FirstOrDefault(b => b.NodeId == node)?.DisplayName ?? node;
        _s.Bans.Remove(node);
        _s.Post($"{name} est débanni. S'il redemande à entrer, tu pourras l'accepter.");
        Fill();
    }

    private void Sound_Click(object sender, RoutedEventArgs e)
    {
        _s.Settings.JoinSound = sender == SoundOn;
        _s.SaveSettings();
    }

    // Gardé en vie : un lecteur libéré trop tôt couperait le son.
    private static readonly System.Media.SoundPlayer Preview = new(new System.IO.MemoryStream(MkwOnline.Core.Chime.Wav()));

    private void TestSound_Click(object sender, RoutedEventArgs e) => Preview.Play();

    private void PlayerNameBox_LostFocus(object sender, RoutedEventArgs e) => SavePlayerName();

    private void PlayerNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SavePlayerName();
    }

    private void SavePlayerName()
    {
        var name = Validation.CleanPlayerName(PlayerNameBox.Text);
        PlayerNameBox.Text = name ?? "";
        if (name == _s.Settings.PlayerName) return;
        _s.Settings.PlayerName = name;
        _s.SaveSettings();
        _s.Post(name is null ? "Pseudo retiré." : $"Pseudo enregistré : {name}.");
    }

    private void SetGameFolder(string folder)
    {
        if (GameInstall.FromFolder(folder) is null)
        {
            _s.Post("mkw.exe est introuvable dans ce dossier.", isError: true);
            return;
        }
        _s.Settings.GameFolder = folder;
        _s.SaveSettings();
        _s.Post("Dossier du jeu enregistré.");
        Fill();
    }

    private async Task DetectAsync()
    {
        _s.Post("Recherche du jeu…");
        var found = await Task.Run(() => GameInstall.Detect(TimeSpan.FromSeconds(10)));
        if (found is null) _s.Post("Mario Kart World n'est pas trouvé sur ce PC. Si le jeu est installé, choisis son dossier (celui qui contient mkw.exe) avec le bouton dossier.", isError: true);
        else SetGameFolder(found);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Dossier qui contient mkw.exe" };
        if (dialog.ShowDialog() == true) SetGameFolder(dialog.FolderName);
    }

    private void Detect_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, DetectAsync);

    private void ModCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ModCombo.SelectedItem is not string mod) return;
        _s.Settings.ModName = mod == NoMod ? null : mod;
        _s.SaveSettings();
    }

    private void AdapterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || AdapterCombo.SelectedItem is not AdapterChoice choice) return;
        _s.Settings.AdapterId = choice.Id;
        _s.SaveSettings();
    }

    private void DeleteKey_Click(object sender, RoutedEventArgs e) => Ui.Fire(_s, () =>
    {
        _s.DeleteCentralKey();
        _s.Post("Token ZeroTier supprimé de ce PC.");
        Fill();
        return Task.CompletedTask;
    });
}
