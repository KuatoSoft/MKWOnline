# Publie une version de MKW Online, en une commande :
#   powershell -ExecutionPolicy Bypass -File publier.ps1
#
# 1. Lance les tests (rien n'est publié s'ils échouent).
# 2. Compile l'exe en un seul fichier, sans .NET à installer.
# 3. Range la release à distribuer, toute propre, sans aucune donnée personnelle :
#      ..\Releases\MKW Online <version>\   (dossier voisin du dépôt)
#        MKW Online.exe
#        Lisez-moi.txt
#        data\      réglages et bannis du joueur (vide au départ)
#        logs\      journal de l'outil : le dossier à envoyer en cas de bug (vide au départ)
#        runtime\   fichiers techniques de WPF (sans eux, .NET les mettrait dans AppData\Local\Temp)
#      + ..\Releases\MKW Online <version>.zip, prêt à envoyer.
# 4. Met à jour « Mon MKW Online\ » (l'outil de ce PC, raccourci du Bureau) en gardant ses data\ et logs\.
#
# Le numéro vient de <Version> dans src\MkwOnline.App\MkwOnline.App.csproj : à augmenter avant chaque publication.
# Une release déjà publiée n'est jamais écrasée (option -Remplacer pour refaire la même version en local).
#
# -Upload : publie AUSSI la version sur GitHub (onglet Releases), pour les mises à jour automatiques. Voir docs\PUBLICATION.md.
#   À lancer dans un terminal VISIBLE : le script demande le jeton GitHub (invite masquée, à coller soi-même),
#   puis Windows demande le mot de passe de la clé de signature. Aucun des deux n'est jamais écrit nulle part.
param([switch]$Remplacer, [switch]$Upload)

$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
$base = Split-Path $repo -Parent
$csproj = Join-Path $repo "src\MkwOnline.App\MkwOnline.App.csproj"
$version = ([xml](Get-Content $csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "Version introuvable dans $csproj" }
if ($version -notmatch '^\d{1,4}\.\d{1,4}\.\d{1,4}$') { throw "Version « $version » : il faut trois nombres, X.Y.Z." }

. (Join-Path $repo "tools\publication-github.ps1")
if ($Upload) {
    # Tout ce qui peut bloquer est vérifié AVANT de compiler : version publiée et sa signature, jeton, code poussé, notes.
    $gh = Start-GitHubPublication -Repo $repo -Version $version
}

$name = "MKW Online $version"
$releases = Join-Path $base "Releases"
$release = Join-Path $releases $name
$zip = "$release.zip"
$dist = Join-Path $base "Mon MKW Online"
$staging = Join-Path $repo "obj\publication"
$exeName = "MKW Online.exe"

Write-Host "== $name ==" -ForegroundColor Cyan

if ((Test-Path $release) -and -not $Remplacer) {
    throw "La release « $name » existe déjà. Augmente <Version> dans le .csproj, ou relance avec -Remplacer pour la refaire."
}
$running = Get-Process -Name "MKW Online", "MKWOnline" -ErrorAction SilentlyContinue
if ($running) { throw "MKW Online est ouvert : ferme-le avant de publier (fichiers utilisés)." }

Write-Host "Tests…"
& dotnet test (Join-Path $repo "MKWOnline.slnx") --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Des tests échouent : rien n'est publié." }

Write-Host "Compilation…"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
& dotnet publish (Join-Path $repo "src\MkwOnline.App") -c Release -r win-x64 --self-contained true --nologo -v q `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $staging
if ($LASTEXITCODE -ne 0) { throw "La compilation a échoué." }

# Ce que la compilation doit donner : l'exe, et les fichiers techniques de WPF. Rien d'autre.
$exe = Join-Path $staging "MKWOnline.exe"
if (-not (Test-Path $exe)) { throw "Exe introuvable dans $staging" }
$natives = Get-ChildItem $staging -Filter *.dll
$others = Get-ChildItem $staging | Where-Object { $_.Name -ne "MKWOnline.exe" -and $_.Extension -ne ".dll" }
if ($others) { throw "Fichiers inattendus dans la compilation : $($others.Name -join ', ')" }

Write-Host "Release…"
if (Test-Path $release) { Remove-Item $release -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force (Join-Path $release "runtime"), (Join-Path $release "data"), (Join-Path $release "logs") | Out-Null
Copy-Item $exe (Join-Path $release $exeName)
$natives | Copy-Item -Destination (Join-Path $release "runtime")

$lisezMoi = @"
MKW Online $version
====================

FRANÇAIS
--------
Place ce dossier où tu veux (par exemple C:\Jeux\MKW Online), mais pas dans « Program Files ».
Lance « MKW Online.exe ».

  data\      Tes réglages et la liste de tes bannis. Garde ce dossier quand tu passes à une nouvelle version.
  logs\      Le journal de l'outil (journal.txt). En cas de bug, envoie ce dossier EN PRIVÉ sur le Discord :
             ni mot de passe ni token dedans, mais ton pseudo Discord et les codes de tes parties.
  runtime\   Fichiers techniques nécessaires à l'affichage. Ne pas toucher.

L'outil n'écrit rien ailleurs sur ton PC, sauf :
  - ton token ZeroTier et ta connexion Discord, chiffrés dans le Gestionnaire d'identifiants de Windows ;
  - le lien « mkwlan:// » qui fait marcher le bouton « Rejoindre » de Discord ;
  - les règles du pare-feu Windows, seulement si tu les autorises.

ENGLISH
-------
Put this folder wherever you like (for example C:\Games\MKW Online), but not in "Program Files".
Run "MKW Online.exe".

  data\      Your settings and your ban list. Keep this folder when you move to a new version.
  logs\      The tool's log (journal.txt). If something goes wrong, send this folder PRIVATELY on Discord:
             no password or token inside, but your Discord name and game codes.
  runtime\   Technical files needed for display. Do not touch.

The tool writes nothing else on your PC, except:
  - your ZeroTier token and your Discord sign-in, encrypted in the Windows Credential Manager;
  - the "mkwlan://" link that makes Discord's "Join" button work;
  - Windows Firewall rules, only if you allow them.
"@
[IO.File]::WriteAllText((Join-Path $release "Lisez-moi.txt"), $lisezMoi.Replace("`r`n", "`n").Replace("`n", "`r`n"), [Text.UTF8Encoding]::new($true))

# Zip fait à la main : des « / » dans les chemins (la norme), et les dossiers vides data\ et logs\ gardés.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in Get-ChildItem $release -Recurse) {
        $entry = "$name/" + $item.FullName.Substring($release.Length + 1).Replace('\', '/')
        if ($item.PSIsContainer) { [void]$archive.CreateEntry("$entry/") }
        else { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $item.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal) }
    }
} finally { $archive.Dispose() }

Write-Host "Outil de ce PC (Mon MKW Online)…"
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item $exe (Join-Path $dist $exeName) -Force
if (Test-Path (Join-Path $dist "runtime")) { Remove-Item (Join-Path $dist "runtime") -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $dist "runtime") | Out-Null
$natives | Copy-Item -Destination (Join-Path $dist "runtime")
Copy-Item (Join-Path $release "Lisez-moi.txt") $dist -Force

Remove-Item $staging -Recurse -Force
Write-Host ""
Write-Host "Release : $release" -ForegroundColor Green
Write-Host "Zip     : $zip" -ForegroundColor Green
Write-Host "Ce PC   : $(Join-Path $dist $exeName)" -ForegroundColor Green

if ($Upload) {
    Complete-GitHubPublication -State $gh -Zip $zip -WorkDir (Join-Path $releases "publication\$version")
}
