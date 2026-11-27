using System.IO;
using System.Windows;
using MkwOnline.App.Theme;
using MkwOnline.Core;
using MkwOnline.Core.Relay;
using MkwOnline.Core.Storage;

namespace MkwOnline.App;

public partial class App : Application
{
    // Une seule fenêtre à la fois : un mutex nommé, au lieu du port réseau de la v1.
    private Mutex? _singleInstance;

    /// <summary>Fichier où un 2e lancement (bouton « Rejoindre » de Discord) dépose le code pour la fenêtre déjà ouverte.</summary>
    public static string PendingJoinFile => Path.Combine(AppPaths.DataDir, "pending-join.txt");

    protected override void OnStartup(StartupEventArgs e)
    {
        var joinId = JoinLink.ParseNetworkId(e.Args.FirstOrDefault());
        AppPaths.MoveOldJournal(AppPaths.DataDir, AppPaths.LogsDir);
        _singleInstance = new Mutex(true, @"Local\MKWOnline.SingleInstance", out var isFirst);
        // Juste après une mise à jour : l'ancienne version est en train de se fermer, on l'attend (20 s au plus).
        if (!isFirst && e.Args.Contains(Services.UpdateService.RestartArgument))
        {
            try { isFirst = _singleInstance.WaitOne(TimeSpan.FromSeconds(20)); }
            catch (AbandonedMutexException) { isFirst = true; }
        }
        Journal.Write($"Lancement v{System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)} depuis {Environment.ProcessPath}"
            + (joinId is null ? " (à la main)" : $" par le bouton Rejoindre ({joinId})")
            + (isFirst ? "" : " : outil déjà ouvert, code transmis à la fenêtre ouverte"));
        if (!isFirst)
        {
            if (joinId is not null)
            {
                // L'outil est déjà ouvert : on lui passe le code, il s'en occupe.
                try { File.WriteAllText(PendingJoinFile, joinId); }
                catch (IOException) { /* tant pis : le joueur collera le code */ }
            }
            else
            {
                MessageBox.Show("MKW Online est déjà ouvert.", "MKW Online", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        // Restes d'une mise à jour : l'ancienne version mise de côté, le dossier de travail.
        if (Environment.ProcessPath is { } runningExe) MkwOnline.Core.Updates.UpdateInstaller.Cleanup(AppPaths.AppDir, runningExe);
        MkwOnline.Core.Updates.UpdateInstaller.ClearStaging(AppPaths.AppDir);

        // Une erreur imprévue ne ferme pas l'outil sans explication.
        DispatcherUnhandledException += (_, args) =>
        {
            Journal.Write($"ERREUR inattendue : {args.Exception}");
            MessageBox.Show($"Une erreur inattendue s'est produite :\n\n{args.Exception.Message}", "MKW Online",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        // Le bouton « Rejoindre » de Discord ouvre cet exe, où qu'il soit rangé.
        try
        {
            if (Environment.ProcessPath is { } exe) JoinLink.Register(exe);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { /* le code se colle à la main */ }

        base.OnStartup(e);
        ThemeManager.Start(this);
        // Langue du logiciel : celle choisie, sinon celle de Windows (l'assistant la fait confirmer au premier lancement).
        Lang.Apply(this, MkwOnline.Core.UiLang.Resolve(MkwOnline.Core.Storage.AppSettings.Load().Language));
        new MainWindow(joinId).Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
