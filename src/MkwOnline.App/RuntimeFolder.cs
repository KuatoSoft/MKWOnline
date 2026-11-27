using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MkwOnline.Core.Storage;

namespace MkwOnline.App;

/// <summary>
/// Les fichiers techniques de WPF (wpfgfx_cor3.dll, D3DCompiler_47_cor3.dll…) sont livrés dans le sous-dossier
/// « runtime » de l'outil, au lieu d'être décompressés par .NET dans AppData\Local\Temp à chaque version.
/// WPF les cherche seulement à côté de l'exe et dans Windows : on les charge donc nous-mêmes depuis « runtime »,
/// au tout début du programme. Une DLL déjà chargée est réutilisée telle quelle quand WPF la demande.
/// </summary>
internal static class RuntimeFolder
{
    // vcruntime140_cor3 d'abord : les autres en dépendent.
    private static readonly string[] Libraries =
        ["vcruntime140_cor3.dll", "PresentationNative_cor3.dll", "wpfgfx_cor3.dll", "PenImc_cor3.dll", "D3DCompiler_47_cor3.dll"];

    [ModuleInitializer]
    internal static void Register()
    {
        if (!Directory.Exists(AppPaths.RuntimeDir)) return; // lancé depuis Visual Studio : les DLL sont à côté de l'exe
        SetDllDirectory(AppPaths.RuntimeDir); // pour les DLL que WPF charge lui-même par leur nom (D3DCompiler)
        foreach (var name in Libraries)
        {
            var path = Path.Combine(AppPaths.RuntimeDir, name);
            if (File.Exists(path)) NativeLibrary.TryLoad(path, out _);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectory(string path);
}
