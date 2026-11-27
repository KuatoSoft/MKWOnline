using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using MkwOnline.Core.Tests.Support;
using MkwOnline.Core.Updates;

namespace MkwOnline.Core.Tests.Updates;

public class UpdateTests
{
    private const string Repo = "KuatoSoft/MKWOnline";

    /// <summary>Une paire de clés de test, comme celle du développeur (ECDSA P-256).</summary>
    private static (ECDsa Private, string Public) NewKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    private static byte[] Manifest(string version = "1.0.4", string? file = null, long size = 3, string sha = "") =>
        Encoding.UTF8.GetBytes($$"""{"version":"{{version}}","file":"{{file ?? $"MKW-Online-{version}.zip"}}","size":{{size}},"sha256":"{{(sha.Length > 0 ? sha : new string('a', 64))}}","notes":"Nouveau"}""");

    // ----- Fiche signée -----

    [Fact]
    public void A_correctly_signed_manifest_is_accepted()
    {
        var (key, pub) = NewKey();
        var data = Manifest();
        var m = UpdateManifest.ReadVerified(data, UpdateSignature.Sign(data, key), pub);
        Assert.Equal("1.0.4", m.Version);
        Assert.Equal("MKW-Online-1.0.4.zip", m.File);
        Assert.True(m.IsNewerThan(new Version(1, 0, 3)));
        Assert.False(m.IsNewerThan(new Version(1, 0, 4, 0)));
        Assert.False(m.IsNewerThan(new Version(1, 1, 0)));
    }

    [Fact]
    public void A_manifest_changed_after_signing_is_refused()
    {
        var (key, pub) = NewKey();
        var signature = UpdateSignature.Sign(Manifest("1.0.4"), key);
        Assert.Throws<UpdateException>(() => UpdateManifest.ReadVerified(Manifest("9.9.9"), signature, pub));
    }

    [Fact]
    public void A_manifest_signed_with_another_key_is_refused()
    {
        var (key, _) = NewKey();
        var (_, otherPub) = NewKey();
        var data = Manifest();
        Assert.Throws<UpdateException>(() => UpdateManifest.ReadVerified(data, UpdateSignature.Sign(data, key), otherPub));
    }

    [Theory]
    [InlineData("1.0", null)]                       // version incomplète
    [InlineData("1.0.4", "../MKW-Online-1.0.4.zip")] // chemin
    [InlineData("1.0.4", "MKW-Online-1.0.5.zip")]    // nom qui ne correspond pas à la version
    [InlineData("1.0.4", "virus.exe")]
    public void Suspicious_fields_are_refused_even_when_signed(string version, string? file)
    {
        var (key, pub) = NewKey();
        var data = Manifest(version, file);
        Assert.Throws<UpdateException>(() => UpdateManifest.ReadVerified(data, UpdateSignature.Sign(data, key), pub));
    }

    [Fact]
    public void A_manifest_without_hash_is_refused()
    {
        var (key, pub) = NewKey();
        var data = Encoding.UTF8.GetBytes("""{"version":"1.0.4","file":"MKW-Online-1.0.4.zip","size":3,"sha256":"","notes":""}""");
        Assert.Throws<UpdateException>(() => UpdateManifest.ReadVerified(data, UpdateSignature.Sign(data, key), pub));
    }

    // ----- Recherche et téléchargement -----

    private sealed class FakeGitHub(Dictionary<string, (HttpStatusCode Status, byte[] Body)> files) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Asked.Add(url);
            var (status, body) = files.TryGetValue(url, out var f) ? f : (HttpStatusCode.NotFound, []);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body), RequestMessage = request });
        }
    }

    private static string Latest(string file) => $"https://github.com/{Repo}/releases/latest/download/{file}";

    [Fact]
    public async Task A_newer_signed_version_is_found_without_any_token()
    {
        var (key, pub) = NewKey();
        var data = Manifest("1.0.4");
        var github = new FakeGitHub(new()
        {
            [Latest(UpdateManifest.ManifestName)] = (HttpStatusCode.OK, data),
            [Latest(UpdateManifest.SignatureName)] = (HttpStatusCode.OK, Encoding.ASCII.GetBytes(UpdateSignature.Sign(data, key))),
        });
        using var client = new UpdateClient(Repo, pub, github);
        var m = await client.CheckAsync(new Version(1, 0, 3));
        Assert.Equal("1.0.4", m?.Version);
        Assert.All(github.Asked, url => Assert.StartsWith("https://github.com/", url));
    }

    [Fact]
    public async Task Same_version_means_nothing_to_do()
    {
        var (key, pub) = NewKey();
        var data = Manifest("1.0.3");
        var github = new FakeGitHub(new()
        {
            [Latest(UpdateManifest.ManifestName)] = (HttpStatusCode.OK, data),
            [Latest(UpdateManifest.SignatureName)] = (HttpStatusCode.OK, Encoding.ASCII.GetBytes(UpdateSignature.Sign(data, key))),
        });
        using var client = new UpdateClient(Repo, pub, github);
        Assert.Null(await client.CheckAsync(new Version(1, 0, 3)));
    }

    [Fact]
    public async Task No_release_yet_is_not_an_error()
    {
        var (_, pub) = NewKey();
        using var client = new UpdateClient(Repo, pub, new FakeGitHub([]));
        Assert.Null(await client.CheckAsync(new Version(1, 0, 3)));
    }

    [Fact]
    public async Task A_missing_signature_is_refused()
    {
        var (_, pub) = NewKey();
        var github = new FakeGitHub(new() { [Latest(UpdateManifest.ManifestName)] = (HttpStatusCode.OK, Manifest()) });
        using var client = new UpdateClient(Repo, pub, github);
        await Assert.ThrowsAsync<UpdateException>(() => client.CheckAsync(new Version(1, 0, 3)));
    }

    [Fact]
    public async Task A_download_that_does_not_match_the_signed_hash_is_deleted()
    {
        using var dir = new TempDir();
        var (_, pub) = NewKey();
        var good = "abc"u8.ToArray();
        var m = UpdateManifest.Parse(Manifest("1.0.4", size: 3, sha: Convert.ToHexString(SHA256.HashData(good)).ToLowerInvariant()));
        var github = new FakeGitHub(new() { [$"https://github.com/{Repo}/releases/download/v1.0.4/MKW-Online-1.0.4.zip"] = (HttpStatusCode.OK, "abd"u8.ToArray()) });
        using var client = new UpdateClient(Repo, pub, github);
        var target = dir.File("update.zip");
        await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAsync(m, target));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task A_download_that_matches_is_kept()
    {
        using var dir = new TempDir();
        var (_, pub) = NewKey();
        var good = "abc"u8.ToArray();
        var m = UpdateManifest.Parse(Manifest("1.0.4", size: 3, sha: Convert.ToHexString(SHA256.HashData(good)).ToLowerInvariant()));
        var github = new FakeGitHub(new() { [$"https://github.com/{Repo}/releases/download/v1.0.4/MKW-Online-1.0.4.zip"] = (HttpStatusCode.OK, good) });
        using var client = new UpdateClient(Repo, pub, github);
        var target = dir.File("update.zip");
        await client.DownloadAsync(m, target);
        Assert.Equal(good, File.ReadAllBytes(target));
    }

    [Theory]
    [InlineData("KuatoSoft/MKWOnline", true)]
    [InlineData("KuatoSoft/MKWOnline/../x", false)]
    [InlineData("https://evil.example/x", false)]
    [InlineData("", false)]
    public void Only_a_plain_github_repository_name_is_accepted(string repo, bool ok) => Assert.Equal(ok, UpdateClient.IsRepository(repo));

    [Fact]
    public void A_development_copy_without_key_never_updates()
    {
        Assert.False(UpdateClient.IsConfigured(Repo, ""));
        Assert.False(UpdateClient.IsConfigured("", "abc"));
    }

    // ----- Préparation et installation sur place -----

    private static string MakeZip(TempDir dir, Action<ZipArchive> fill)
    {
        var path = dir.File("release.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        fill(zip);
        return path;
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open());
        w.Write(content);
    }

    [Fact]
    public void Staging_keeps_only_the_exe_readme_and_runtime()
    {
        using var dir = new TempDir();
        var zip = MakeZip(dir, z =>
        {
            z.CreateEntry("MKW Online 1.0.4/data/");
            z.CreateEntry("MKW Online 1.0.4/logs/");
            Add(z, "MKW Online 1.0.4/MKW Online.exe", "nouvel exe");
            Add(z, "MKW Online 1.0.4/Lisez-moi.txt", "lisez-moi");
            Add(z, "MKW Online 1.0.4/runtime/wpfgfx_cor3.dll", "dll");
        });
        var staged = dir.File("staged");
        UpdateInstaller.Stage(zip, staged);
        Assert.Equal("nouvel exe", File.ReadAllText(Path.Combine(staged, "MKW Online.exe")));
        Assert.Equal("dll", File.ReadAllText(Path.Combine(staged, "runtime", "wpfgfx_cor3.dll")));
    }

    [Theory]
    [InlineData("MKW Online 1.0.4/../evil.exe")]
    [InlineData("MKW Online 1.0.4/data/settings.json")]  // ne doit jamais écraser les réglages du joueur
    [InlineData("MKW Online 1.0.4/autre.exe")]
    [InlineData("MKW Online 1.0.4/runtime/sous/x.dll")]
    public void Staging_refuses_anything_unexpected(string entry)
    {
        using var dir = new TempDir();
        var zip = MakeZip(dir, z =>
        {
            Add(z, "MKW Online 1.0.4/MKW Online.exe", "exe");
            Add(z, entry, "piège");
        });
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(zip, dir.File("staged")));
    }

    [Fact]
    public void Apply_replaces_exe_and_runtime_but_never_data_or_logs()
    {
        using var dir = new TempDir();
        var app = dir.File("MKW Online");
        Directory.CreateDirectory(Path.Combine(app, "runtime"));
        Directory.CreateDirectory(Path.Combine(app, "data"));
        Directory.CreateDirectory(Path.Combine(app, "logs"));
        var exe = Path.Combine(app, "MKW Online.exe");
        File.WriteAllText(exe, "ancien exe");
        File.WriteAllText(Path.Combine(app, "runtime", "wpfgfx_cor3.dll"), "ancienne dll");
        File.WriteAllText(Path.Combine(app, "data", "settings.json"), "mes réglages");
        File.WriteAllText(Path.Combine(app, "logs", "journal.txt"), "mon journal");

        var staged = dir.File("staged");
        Directory.CreateDirectory(Path.Combine(staged, "runtime"));
        File.WriteAllText(Path.Combine(staged, "MKW Online.exe"), "nouvel exe");
        File.WriteAllText(Path.Combine(staged, "runtime", "wpfgfx_cor3.dll"), "nouvelle dll");

        UpdateInstaller.Apply(app, exe, staged);

        Assert.Equal("nouvel exe", File.ReadAllText(exe));
        Assert.Equal("nouvelle dll", File.ReadAllText(Path.Combine(app, "runtime", "wpfgfx_cor3.dll")));
        Assert.Equal("mes réglages", File.ReadAllText(Path.Combine(app, "data", "settings.json")));
        Assert.Equal("mon journal", File.ReadAllText(Path.Combine(app, "logs", "journal.txt")));
        Assert.Equal("ancien exe", File.ReadAllText(exe + ".old")); // gardé jusqu'au redémarrage

        UpdateInstaller.Cleanup(app, exe);
        Assert.False(File.Exists(exe + ".old"));
        Assert.False(Directory.Exists(Path.Combine(app, "runtime.old")));
    }

    [Fact]
    public void A_failed_install_puts_the_old_version_back()
    {
        using var dir = new TempDir();
        var app = dir.File("MKW Online");
        Directory.CreateDirectory(Path.Combine(app, "runtime"));
        var exe = Path.Combine(app, "MKW Online.exe");
        File.WriteAllText(exe, "ancien exe");
        File.WriteAllText(Path.Combine(app, "runtime", "wpfgfx_cor3.dll"), "ancienne dll");

        var staged = dir.File("staged");
        Directory.CreateDirectory(Path.Combine(staged, "runtime"));
        File.WriteAllText(Path.Combine(staged, "MKW Online.exe"), "nouvel exe");
        var newDll = Path.Combine(staged, "runtime", "wpfgfx_cor3.dll");
        File.WriteAllText(newDll, "nouvelle dll");

        // La nouvelle DLL est verrouillée : la copie échoue au milieu de l'installation.
        using (new FileStream(newDll, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<UpdateException>(() => UpdateInstaller.Apply(app, exe, staged));

        Assert.Equal("ancien exe", File.ReadAllText(exe));
        Assert.Equal("ancienne dll", File.ReadAllText(Path.Combine(app, "runtime", "wpfgfx_cor3.dll")));
    }
}
