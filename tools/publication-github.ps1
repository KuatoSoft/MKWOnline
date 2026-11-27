# Publication d'une version sur GitHub, utilisé par publier.ps1 -Upload (ne pas lancer seul).
#
# Chaîne de confiance :
#  - la fiche de version (mkwonline-release.json : numéro, nom du zip, taille, empreinte SHA-256, nouveautés)
#    est SIGNÉE avec la clé privée de ce PC (magasin Windows, non exportable, mot de passe demandé par Windows) ;
#  - l'outil des joueurs vérifie cette signature avec la clé publique intégrée (tools\update-public-key.txt),
#    puis l'empreinte du zip : un jeton GitHub volé ne suffit pas pour faire installer une fausse version.
#
# Le jeton GitHub (fine-grained, ce dépôt seulement, « Contents : Read and write ») est demandé à une invite masquée,
# gardé en mémoire le temps du script, jamais écrit ni affiché.

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$script:SigningSubject = "CN=MKW Online Updates"
$script:SpkiPrefix = [byte[]](0x30,0x59,0x30,0x13,0x06,0x07,0x2a,0x86,0x48,0xce,0x3d,0x02,0x01,0x06,0x08,0x2a,0x86,0x48,0xce,0x3d,0x03,0x01,0x07,0x03,0x42,0x00)

function Stop-Publication([string]$Message) {
    Write-Host ""
    Write-Host $Message -ForegroundColor Red
    throw "Publication arrêtée."
}

# ----- Clé publique (tools\update-public-key.txt) -----

function Get-PublicKeyBytes([string]$Repo) {
    $file = Join-Path $Repo "tools\update-public-key.txt"
    if (-not (Test-Path $file)) { Stop-Publication "Pas de clé de signature : lance d'abord tools\nouvelle-cle-signature.ps1 (une seule fois)." }
    $spki = [Convert]::FromBase64String((Get-Content $file -Raw).Trim())
    if ($spki.Length -ne 91 -or (Compare-Object $spki[0..25] $script:SpkiPrefix)) { Stop-Publication "tools\update-public-key.txt n'est pas une clé publique P-256 valide." }
    return ,$spki
}

function New-VerifierKey([byte[]]$Spki) {
    $q = New-Object Security.Cryptography.ECPoint
    $q.X = [byte[]]$Spki[27..58]
    $q.Y = [byte[]]$Spki[59..90]
    $p = New-Object Security.Cryptography.ECParameters
    $p.Curve = [Security.Cryptography.ECCurve+NamedCurves]::nistP256
    $p.Q = $q
    return [Security.Cryptography.ECDsa]::Create($p)
}

function Test-Signature([byte[]]$Data, [string]$SignatureBase64, [byte[]]$Spki) {
    try {
        $key = New-VerifierKey $Spki
        return $key.VerifyData($Data, [Convert]::FromBase64String($SignatureBase64.Trim()), [Security.Cryptography.HashAlgorithmName]::SHA256)
    } catch { return $false }
}

# ----- Appels GitHub -----

function Invoke-GitHub([string]$Method, [string]$Url, $Body, [string]$Token, [string]$InFile, [string]$ContentType = "application/json; charset=utf-8") {
    $headers = @{ Accept = "application/vnd.github+json"; "X-GitHub-Api-Version" = "2022-11-28"; "User-Agent" = "MKWOnline-publier" }
    if ($Token) { $headers.Authorization = "Bearer $Token" }
    $params = @{ Method = $Method; Uri = $Url; Headers = $headers; UseBasicParsing = $true }
    if ($InFile) { $params.InFile = $InFile; $params.ContentType = $ContentType }
    elseif ($null -ne $Body) { $params.Body = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 6)); $params.ContentType = $ContentType }
    return Invoke-RestMethod @params
}

function Get-StatusCode($ErrorRecord) {
    try { return [int]$ErrorRecord.Exception.Response.StatusCode } catch { return 0 }
}

# Télécharge sans jeton (comme le ferait l'outil d'un joueur). $null si le fichier n'existe pas (404).
function Get-Anonymous([string]$Url) {
    $tmp = [IO.Path]::GetTempFileName()
    try {
        Invoke-WebRequest -Uri $Url -OutFile $tmp -UseBasicParsing -Headers @{ "User-Agent" = "MKWOnline-publier" } | Out-Null
        return ,[IO.File]::ReadAllBytes($tmp)
    } catch {
        if ((Get-StatusCode $_) -eq 404) { return $null }
        throw
    } finally { Remove-Item $tmp -Force -ErrorAction SilentlyContinue }
}

# ----- Notes de version (CHANGELOG.md, section « ## X.Y.Z ») -----

function Get-ReleaseNotes([string]$Repo, [string]$Version) {
    $file = Join-Path $Repo "CHANGELOG.md"
    if (-not (Test-Path $file)) { Stop-Publication "CHANGELOG.md introuvable." }
    $lines = [IO.File]::ReadAllLines($file, [Text.Encoding]::UTF8)
    $start = [Array]::FindIndex($lines, [Predicate[string]]{ param($l) $l -match "^##\s+$([regex]::Escape($Version))\b" })
    if ($start -lt 0) { Stop-Publication "Pas de section « ## $Version » dans CHANGELOG.md : écris d'abord les nouveautés de cette version." }
    $notes = New-Object Collections.Generic.List[string]
    for ($i = $start + 1; $i -lt $lines.Length -and $lines[$i] -notmatch '^##\s'; $i++) { $notes.Add($lines[$i]) }
    $text = ($notes -join "`n").Trim()
    if (-not $text) { Stop-Publication "La section « ## $Version » de CHANGELOG.md est vide." }
    return $text
}

# ----- 1. Avant de compiler -----

function Start-GitHubPublication([string]$Repo, [string]$Version) {
    Write-Host "Vérifications avant publication…" -ForegroundColor Cyan
    $ghRepo = (Get-Content (Join-Path $Repo "tools\update-repo.txt") -Raw).Trim()
    if ($ghRepo -notmatch '^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$') { Stop-Publication "tools\update-repo.txt invalide." }
    if (-not (Test-Path (Join-Path $Repo "tools\relay-url.txt"))) { Stop-Publication "tools\relay-url.txt manque : l'exe publié n'aurait pas d'adresse de relais." }
    $spki = Get-PublicKeyBytes $Repo
    $notes = Get-ReleaseNotes $Repo $Version

    # Code : tout est commité, et c'est exactement ce qui est sur GitHub.
    $dirty = & git -C $Repo status --porcelain
    if ($dirty) { Stop-Publication "Des changements ne sont pas commités : commite (et pousse) d'abord.`n$($dirty -join "`n")" }
    $head = (& git -C $Repo rev-parse HEAD).Trim()

    # 0. La version publiée aujourd'hui, lue SANS jeton, et sa signature.
    $base = "https://github.com/$ghRepo/releases/latest/download"
    $published = Get-Anonymous "$base/mkwonline-release.json"
    if ($null -ne $published) {
        $sig = Get-Anonymous "$base/mkwonline-release.json.sig"
        if ($null -eq $sig -or -not (Test-Signature $published ([Text.Encoding]::ASCII.GetString($sig)) $spki)) {
            Stop-Publication "ALERTE : la version publiée sur GitHub n'a pas une signature valide. Quelqu'un a peut-être touché aux releases.`nNe publie rien : vérifie ton compte GitHub (sessions, applications, jetons), change ton mot de passe."
        }
        $current = ([Text.Encoding]::UTF8.GetString($published) | ConvertFrom-Json).version
        if ([version]$Version -le [version]$current) { Stop-Publication "La version $Version n'est pas plus récente que celle publiée ($current)." }
        Write-Host "  Version publiée : $current (signature valide)."
    } else {
        Write-Host "  Aucune version publiée pour l'instant : ce sera la première."
    }

    # Jeton : collé par l'utilisateur, invisible, en mémoire seulement.
    Write-Host ""
    Write-Host "Colle ton jeton GitHub (clic droit, puis Entrée). Rien ne s'affiche : c'est normal." -ForegroundColor Yellow
    $secure = Read-Host -AsSecureString "Jeton"
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { $token = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
    $token = $token.Trim()
    if ($token -like "ghp_*") { Stop-Publication "C'est un jeton « classique » (ghp_) : il ouvre tout ton compte. Crée un jeton fine-grained limité à $ghRepo." }
    if ($token -notlike "github_pat_*") { Stop-Publication "Ce n'est pas un jeton GitHub fine-grained (il commence par github_pat_)." }

    try { $info = Invoke-GitHub GET "https://api.github.com/repos/$ghRepo" $null $token }
    catch { Stop-Publication "Le jeton n'ouvre pas $ghRepo (erreur $(Get-StatusCode $_)). Vérifie le dépôt choisi pour le jeton." }
    if ($info.private) { Stop-Publication "$ghRepo est privé : les joueurs ne pourraient pas lire les mises à jour." }

    $remoteHead = (Invoke-GitHub GET "https://api.github.com/repos/$ghRepo/commits/$($info.default_branch)" $null $token).sha
    if ($remoteHead -ne $head) { Stop-Publication "Le code de ce PC ($($head.Substring(0,7))) n'est pas celui de GitHub ($($remoteHead.Substring(0,7)) sur $($info.default_branch)). Pousse d'abord le code." }

    try {
        Invoke-GitHub GET "https://api.github.com/repos/$ghRepo/releases/tags/v$Version" $null $token | Out-Null
        Stop-Publication "La release v$Version existe déjà sur GitHub (même en brouillon) : une version publiée ne se remplace pas, passe à la suivante."
    } catch { if ((Get-StatusCode $_) -ne 404) { throw } }

    Write-Host "  Jeton accepté, code à jour sur GitHub, v$Version libre." -ForegroundColor Green
    return @{ Repo = $ghRepo; Token = $token; Version = $Version; Head = $head; Notes = $notes; Spki = $spki; Branch = $info.default_branch }
}

# ----- 2. Après la compilation : signer, envoyer, vérifier -----

function Complete-GitHubPublication($State, [string]$Zip, [string]$WorkDir) {
    $ver = $State.Version
    $asset = "MKW-Online-$ver.zip"
    New-Item -ItemType Directory -Force $WorkDir | Out-Null

    # Fiche de version, puis signature (Windows demande le mot de passe de la clé).
    $hash = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{ version = $ver; file = $asset; size = (Get-Item $Zip).Length; sha256 = $hash; notes = $State.Notes }
    $json = $manifest | ConvertTo-Json -Depth 3
    $manifestPath = Join-Path $WorkDir "mkwonline-release.json"
    [IO.File]::WriteAllText($manifestPath, $json, (New-Object Text.UTF8Encoding($false)))
    $bytes = [IO.File]::ReadAllBytes($manifestPath)

    $certs = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq $script:SigningSubject)
    $cert = $certs | Where-Object {
        $p = $_.PublicKey.EncodedKeyValue.RawData
        -not (Compare-Object ($script:SpkiPrefix + $p) $State.Spki)
    } | Select-Object -First 1
    if (-not $cert) { Stop-Publication "La clé de signature correspondant à tools\update-public-key.txt n'est pas dans le magasin Windows de ce PC." }

    Write-Host "Signature : Windows va demander le mot de passe de la clé…" -ForegroundColor Yellow
    $private = [Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPrivateKey($cert)
    $signature = [Convert]::ToBase64String($private.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256))
    if (-not (Test-Signature $bytes $signature $State.Spki)) { Stop-Publication "La signature produite ne se vérifie pas avec la clé publique : rien n'est envoyé." }
    $sigPath = "$manifestPath.sig"
    [IO.File]::WriteAllText($sigPath, $signature, [Text.Encoding]::ASCII)
    Write-Host "  Fiche signée." -ForegroundColor Green

    # Brouillon, envoi des 3 fichiers, puis publication d'un coup.
    $api = "https://api.github.com/repos/$($State.Repo)"
    Write-Host "Envoi sur GitHub…"
    $release = Invoke-GitHub POST "$api/releases" @{ tag_name = "v$ver"; target_commitish = $State.Head; name = "MKW Online $ver"; body = $State.Notes; draft = $true } $State.Token
    $upload = "https://uploads.github.com/repos/$($State.Repo)/releases/$($release.id)/assets"
    Invoke-GitHub POST "$upload`?name=$asset" $null $State.Token $Zip "application/zip" | Out-Null
    Invoke-GitHub POST "$upload`?name=mkwonline-release.json" $null $State.Token $manifestPath "application/json" | Out-Null
    Invoke-GitHub POST "$upload`?name=mkwonline-release.json.sig" $null $State.Token $sigPath "text/plain" | Out-Null
    Invoke-GitHub PATCH "$api/releases/$($release.id)" @{ draft = $false; make_latest = "true" } $State.Token | Out-Null
    $State.Token = $null

    # Contrôle final, de l'extérieur, sans jeton : ce que verront les outils des joueurs.
    Write-Host "Vérification depuis l'extérieur…"
    Start-Sleep -Seconds 5
    $base = "https://github.com/$($State.Repo)/releases/latest/download"
    $online = Get-Anonymous "$base/mkwonline-release.json"
    $onlineSig = Get-Anonymous "$base/mkwonline-release.json.sig"
    if ($null -eq $online -or $null -eq $onlineSig -or -not (Test-Signature $online ([Text.Encoding]::ASCII.GetString($onlineSig)) $State.Spki)) {
        Stop-Publication "La version en ligne ne se vérifie pas (signature). Regarde la release sur GitHub et préviens avant toute autre publication."
    }
    $seen = ([Text.Encoding]::UTF8.GetString($online) | ConvertFrom-Json).version
    if ($seen -ne $ver) { Write-Host "  GitHub annonce encore $seen (cache de quelques minutes) : revérifie un peu plus tard." -ForegroundColor Yellow }
    else { Write-Host "  En ligne : version $ver, signature valide." -ForegroundColor Green }
    Write-Host "Page : https://github.com/$($State.Repo)/releases/tag/v$ver" -ForegroundColor Green
}
