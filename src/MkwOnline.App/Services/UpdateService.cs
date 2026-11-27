using System.Diagnostics;
using System.IO;
using System.Reflection;
using MkwOnline.Core;
using MkwOnline.Core.Storage;
using MkwOnline.Core.Updates;

namespace MkwOnline.App.Services;

public enum UpdateState { Off, Idle, Downloading, Ready, Installing }

/// <summary>
/// Mises à jour de l'outil depuis les Releases GitHub du projet :
/// recherche 15 s après le démarrage puis toutes les heures, téléchargement en arrière-plan, vérification de la signature
/// et de l'empreinte, puis installation dans le dossier de l'outil (jamais dans AppData).
/// L'installation se fait sur un clic, ou toute seule quand aucune partie n'est ouverte et que le jeu est fermé.
/// </summary>
public sealed class UpdateService : IDisposable
{
    /// <summary>Argument passé à la nouvelle version qui démarre : elle attend que l'ancienne soit fermée.</summary>
    public const string RestartArgument = "--apres-mise-a-jour";

    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);

    private readonly UpdateClient? _client;
    private readonly Version _current;
    private CancellationTokenSource? _cancel;
    private bool _busy;

    public UpdateService()
    {
        var assembly = Assembly.GetExecutingAssembly();
        _current = assembly.GetName().Version ?? new Version(0, 0, 0);
        var meta = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value);
        meta.TryGetValue("UpdateRepository", out var repo);
        meta.TryGetValue("UpdatePublicKey", out var key);
        // Copie de développement (pas de dossier runtime\, ou pas de clé intégrée) : jamais de mise à jour.
        if (UpdateClient.IsConfigured(repo, key) && Directory.Exists(AppPaths.RuntimeDir) && Environment.ProcessPath is not null)
        {
            _client = new UpdateClient(repo!, key!);
            State = UpdateState.Idle;
        }
    }

    public UpdateState State { get; private set; } = UpdateState.Off;
    public double Progress { get; private set; }
    public UpdateManifest? Available { get; private set; }

    /// <summary>L'état a changé (à afficher dans la barre d'état).</summary>
    public event Action? Changed;

    /// <summary>La nouvelle version est installée et lancée : l'outil doit se fermer tout de suite.</summary>
    public event Action? RestartRequested;

    public string? PageUrl => Available is { } m ? _client?.PageUrl(m) : null;

    public void Start()
    {
        if (_client is null) return;
        _cancel = new CancellationTokenSource();
        _ = LoopAsync(_cancel.Token);
    }

    private async Task LoopAsync(CancellationToken cancel)
    {
        try
        {
            await Task.Delay(FirstCheck, cancel);
            // L'ancienne version a eu le temps de se fermer : on finit son ménage (fait aussi au démarrage).
            if (Environment.ProcessPath is { } exe) UpdateInstaller.Cleanup(AppPaths.AppDir, exe);
            while (!cancel.IsCancellationRequested)
            {
                await CheckNowAsync();
                await Task.Delay(Every, cancel);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Cherche une nouvelle version et, s'il y en a une, la télécharge et la prépare.</summary>
    public async Task CheckNowAsync()
    {
        if (_client is null || _busy || State is UpdateState.Ready or UpdateState.Installing) return;
        _busy = true;
        try
        {
            var m = await _client.CheckAsync(_current);
            if (m is null) return;
            Journal.Write($"Mise à jour : version {m.Version} trouvée, téléchargement.");
            Available = m;
            SetState(UpdateState.Downloading, 0);
            var staging = UpdateInstaller.StagingDir(AppPaths.AppDir);
            var zip = Path.Combine(staging, m.File);
            await _client.DownloadAsync(m, zip, new Progress<double>(p => SetState(UpdateState.Downloading, p)));
            UpdateInstaller.Stage(zip, Path.Combine(staging, m.Version));
            File.Delete(zip);
            Journal.Write($"Mise à jour : version {m.Version} prête.");
            SetState(UpdateState.Ready, 1);
        }
        catch (Exception e) when (e is UpdateException or System.Net.Http.HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException
                                      or System.IO.InvalidDataException)
        {
            // Pas de message à l'écran : on réessaiera dans une heure. Le journal garde la trace.
            Journal.Write($"Mise à jour : {e.Message}");
            UpdateInstaller.ClearStaging(AppPaths.AppDir);
            Available = null;
            SetState(UpdateState.Idle, 0);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Installe la version prête, lance la nouvelle et demande à l'outil de se fermer.</summary>
    public void InstallAndRestart()
    {
        if (State != UpdateState.Ready || Available is not { } m || Environment.ProcessPath is not { } exe) return;
        SetState(UpdateState.Installing, 1);
        try
        {
            UpdateInstaller.Apply(AppPaths.AppDir, exe, Path.Combine(UpdateInstaller.StagingDir(AppPaths.AppDir), m.Version));
            WhatsNew.Save(m.Version, m.Notes);
            Journal.Write($"Mise à jour : version {m.Version} installée, redémarrage.");
            Process.Start(new ProcessStartInfo(exe, RestartArgument) { UseShellExecute = false, WorkingDirectory = AppPaths.AppDir });
            RestartRequested?.Invoke();
        }
        catch (Exception e) when (e is UpdateException or System.ComponentModel.Win32Exception or IOException)
        {
            Journal.Write($"Mise à jour : installation impossible : {e.Message}");
            UpdateInstaller.ClearStaging(AppPaths.AppDir);
            Available = null;
            SetState(UpdateState.Idle, 0);
            throw new UpdateException(e.Message);
        }
    }

    private void SetState(UpdateState state, double progress)
    {
        State = state;
        Progress = progress;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _cancel?.Cancel();
        _client?.Dispose();
    }
}

/// <summary>Les nouveautés de la version qui vient d'être installée, montrées une fois au redémarrage (data\whats-new.txt).</summary>
public static class WhatsNew
{
    private static string FilePath => Path.Combine(AppPaths.DataDir, "whats-new.txt");

    public static void Save(string version, string notes)
    {
        try { File.WriteAllText(FilePath, version + "\n" + notes); }
        catch (IOException) { }
    }

    /// <summary>(version, nouveautés) s'il y en a, puis le fichier est supprimé.</summary>
    public static (string Version, string Notes)? Take()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var text = File.ReadAllText(FilePath);
            File.Delete(FilePath);
            var split = text.IndexOf('\n');
            return split < 0 ? (text.Trim(), "") : (text[..split].Trim(), text[(split + 1)..].Trim());
        }
        catch (IOException) { return null; }
    }
}
