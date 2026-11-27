using System.ComponentModel;
using System.IO;
using System.Net.Http;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.App.Services;

/// <summary>Un écran de l'outil. L'actualisation régulière n'appelle que l'écran affiché.</summary>
public interface IPage
{
    void Attach(AppServices services);
    Task RefreshAsync();
}

/// <summary>
/// Exécution des actions de l'interface : les erreurs prévues (ZeroTier, fichiers, saisie)
/// deviennent un message clair dans la barre d'état au lieu de faire planter l'outil.
/// </summary>
public static class Ui
{
    public static async Task RunAsync(AppServices services, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (IsExpected(e))
        {
            services.Post(e.Message, isError: true);
        }
    }

    /// <summary>Pour les gestionnaires d'événements (clics) : lance l'action sans attendre.</summary>
    public static async void Fire(AppServices services, Func<Task> action) => await RunAsync(services, action);

    private static bool IsExpected(Exception e) => e is ZeroTierException
        or InvalidOperationException
        or ArgumentException
        or IOException
        or UnauthorizedAccessException
        or Win32Exception
        or HttpRequestException;
}
