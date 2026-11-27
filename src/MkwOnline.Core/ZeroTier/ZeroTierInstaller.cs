using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MkwOnline.Core.Storage;

namespace MkwOnline.Core.ZeroTier;

/// <summary>
/// Installe ZeroTier tout seul : d'abord avec winget (dépôt de Microsoft), sinon avec l'installateur
/// officiel, téléchargé dans data\ et lancé seulement s'il est signé par « ZeroTier, Inc. ».
/// Windows demande une fois « Oui » (droits administrateur).
/// </summary>
public static class ZeroTierInstaller
{
    public const string WingetId = "ZeroTier.ZeroTierOne";
    public const string MsiUrl = "https://download.zerotier.com/dist/ZeroTier%20One.msi";
    public const string Publisher = "ZeroTier, Inc.";

    private static string DesktopUi => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "ZeroTier", "One", "zerotier_desktop_ui.exe");

    public static async Task InstallAsync(IProgress<string> progress, CancellationToken ct = default)
    {
        if (ZeroTierLocal.IsInstalled)
        {
            progress.Report("ZeroTier est déjà installé.");
            StartDesktopUi();
            return;
        }

        progress.Report("Installation de ZeroTier… Répondez « Oui » à Windows.");
        var winget = await RunWingetAsync(ct);
        if (winget is { } code && IsUserCancel(code)) throw Cancelled();
        if (!ZeroTierLocal.IsInstalled) await InstallFromMsiAsync(progress, ct);
        if (!ZeroTierLocal.IsInstalled) throw new ZeroTierException("L'installation de ZeroTier n'a pas abouti. Réessayez, ou installez-le depuis zerotier.com.");

        progress.Report("ZeroTier est installé. Démarrage…");
        StartDesktopUi();
    }

    private static async Task InstallFromMsiAsync(IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Téléchargement de ZeroTier depuis son site officiel…");
        var msi = await DownloadMsiAsync(ct);
        try
        {
            progress.Report("Vérification de la signature de ZeroTier…");
            if (!IsSignedByZeroTier(msi))
                throw new ZeroTierException($"Le fichier téléchargé n'est pas signé par {Publisher}. Installation annulée par sécurité.");

            progress.Report("Installation de ZeroTier… Répondez « Oui » à Windows.");
            int code;
            try
            {
                code = await RunAsync(new ProcessStartInfo("msiexec.exe", $"/i \"{msi}\" /qb /norestart") { UseShellExecute = true, Verb = "runas" }, ct);
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                throw Cancelled();
            }
            if (IsUserCancel(code)) throw Cancelled();
            if (!IsMsiSuccess(code)) throw new ZeroTierException($"L'installateur de ZeroTier a échoué (code {code}).");
        }
        finally
        {
            try { File.Delete(msi); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sera écrasé la prochaine fois */ }
        }
    }

    private static async Task<string> DownloadMsiAsync(CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.DataDir, "downloads");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "ZeroTierOne.msi");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        try
        {
            await using var source = await http.GetStreamAsync(MsiUrl, ct);
            await using var target = File.Create(file);
            await source.CopyToAsync(target, ct);
        }
        catch (HttpRequestException e)
        {
            throw new ZeroTierException("Téléchargement de ZeroTier impossible. Vérifiez votre connexion Internet.", e);
        }
        return file;
    }

    /// <summary>Lance winget. Null s'il n'existe pas sur ce PC, sinon son code de sortie.</summary>
    private static async Task<int?> RunWingetAsync(CancellationToken ct)
    {
        try
        {
            return await RunAsync(new ProcessStartInfo("winget",
                $"install --id {WingetId} -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity")
            { UseShellExecute = false, CreateNoWindow = true }, ct);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static async Task<int> RunAsync(ProcessStartInfo start, CancellationToken ct)
    {
        using var process = Process.Start(start) ?? throw new ZeroTierException("Impossible de lancer l'installation.");
        await process.WaitForExitAsync(ct);
        return process.ExitCode;
    }

    /// <summary>L'appli ZeroTier crée au premier lancement le jeton qui permet à l'outil de lui parler.</summary>
    private static void StartDesktopUi()
    {
        try
        {
            if (File.Exists(DesktopUi)) Process.Start(new ProcessStartInfo(DesktopUi) { UseShellExecute = true });
        }
        catch (Win32Exception) { /* l'outil le dira si ZeroTier n'est pas prêt */ }
    }

    private static ZeroTierException Cancelled()
        => new("Installation annulée : il faut répondre « Oui » à Windows pour installer ZeroTier.");

    internal static bool IsMsiSuccess(int code) => code is 0 or 1641 or 3010;

    /// <summary>1602 et 1223 : l'utilisateur a refusé ; 0x800704C7 : la même chose, renvoyée par winget.</summary>
    internal static bool IsUserCancel(int code) => code is 1602 or 1223 or unchecked((int)0x800704C7);

    // ----- Signature : valide (WinVerifyTrust) ET au nom de ZeroTier, Inc. -----

    public static bool IsSignedByZeroTier(string file) => VerifyAuthenticode(file) && IsTrustedPublisher(SignerSubject(file));

    /// <summary>Le certificat est-il au nom de ZeroTier, Inc. (CN ou O, guillemets ou non, sans tenir compte de la casse) ?</summary>
    internal static bool IsTrustedPublisher(string? subject)
    {
        // Valeur exacte de CN ou O : « ZeroTier, Inc. Fake » ne passe pas.
        return subject is not null && System.Text.RegularExpressions.Regex.IsMatch(subject,
            @"(^|,\s*)(CN|O)=""?ZeroTier, Inc\.""?\s*(,|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static string? SignerSubject(string file)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = X509Certificate.CreateFromSignedFile(file);
#pragma warning restore SYSLIB0057
            return cert.Subject;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static bool VerifyAuthenticode(string file)
    {
        var fileInfo = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = file };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,        // WTD_UI_NONE
                dwUnionChoice = 1,     // WTD_CHOICE_FILE
                pFile = pFile,
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
        }
        finally
        {
            Marshal.DestroyStructure<WinTrustFileInfo>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WinTrustData data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
