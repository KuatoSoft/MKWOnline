using System.Text.Json;

namespace MkwOnline.Core.Storage;

/// <summary>Réglages de l'outil. Aucun secret ici : le token ZeroTier est dans le coffre de Windows.</summary>
public sealed class AppSettings
{
    /// <summary>Valeur de <see cref="AdapterId"/> qui veut dire « l'IP ZeroTier de la partie ».</summary>
    public const string AutoAdapter = "auto";

    /// <summary>
    /// Adresse du relais intégrée à l'outil : les joueurs n'ont rien à coller.
    /// Elle n'est pas dans le code source : elle vient de tools\relay-url.txt (fichier local, hors de git),
    /// intégré à l'exe à la compilation. Vide pour une copie compilée sans ce fichier : l'adresse se règle alors dans Réglages.
    /// </summary>
    public static string DefaultRelayUrl { get; } =
        System.Reflection.Assembly.GetEntryAssembly()?
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "RelayUrl")?.Value ?? "";

    /// <summary>Adresse du relais Cloudflare (https), si elle a été changée dans Réglages. Pas un secret.</summary>
    public string? RelayUrl { get; set; }

    /// <summary>Relais à utiliser : celui des Réglages, sinon celui intégré à l'outil. Calculé : jamais écrit dans settings.json.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveRelayUrl => string.IsNullOrWhiteSpace(RelayUrl) ? DefaultRelayUrl : RelayUrl;

    /// <summary>Largeur de la fenêtre à la dernière fermeture (la hauteur suit, au ratio 16:10). Vide = taille normale.</summary>
    public double? WindowWidth
    {
        get => _windowWidth;
        // Jamais de valeur infinie ou NaN : elle ferait échouer l'enregistrement de TOUS les réglages.
        set => _windowWidth = value is { } w && double.IsFinite(w) && w > 0 ? w : null;
    }
    private double? _windowWidth;

    /// <summary>Carillon quand un joueur demande à rejoindre (activé par défaut).</summary>
    public bool JoinSound { get; set; } = true;

    /// <summary>L'assistant du premier lancement a été terminé.</summary>
    public bool SetupDone { get; set; }

    /// <summary>Langue du logiciel (fr, en, de, it, es, pt-BR). Null : pas encore choisie, celle de Windows.</summary>
    public string? Language { get; set; }

    /// <summary>Pseudo du joueur, affiché à la place de « Joueur-xxxx » quand il héberge.</summary>
    public string? PlayerName { get; set; }

    public string? GameFolder { get; set; }

    /// <summary>Réglage réseau du jeu noté avant la partie, remis après (null : l'outil n'a rien changé).</summary>
    public MkwOnline.Core.Game.GameLauncher.LanBackup? GameLanBefore { get; set; }

    public string? ModName { get; set; }
    public string AdapterId { get; set; } = AutoAdapter;
    public string? LastHostedNetworkId { get; set; }

    /// <summary>Parties rejointes par l'outil : les seules qu'il coupera (jamais les autres réseaux ZeroTier).</summary>
    public List<string> OpenParties { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Charge les réglages. Un fichier absent ou abîmé donne les réglages par défaut.</summary>
    public static AppSettings Load(string? path = null)
    {
        path ??= AppPaths.SettingsFile;
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings()
                : new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(string? path = null)
        => AtomicFile.WriteAllText(path ?? AppPaths.SettingsFile, JsonSerializer.Serialize(this, Json));
}
