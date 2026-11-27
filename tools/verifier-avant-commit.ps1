# Contrôle avant commit : aucun secret ni aucune donnée personnelle ne doit entrer dans ce dépôt PUBLIC.
#   powershell -ExecutionPolicy Bypass -File tools\verifier-avant-commit.ps1            (ce qui va être commité)
#   powershell -ExecutionPolicy Bypass -File tools\verifier-avant-commit.ps1 -Tout      (tous les fichiers suivis)
#   powershell -ExecutionPolicy Bypass -File tools\verifier-avant-commit.ps1 -Installer (le lancer avant chaque commit)
#
# Il cherche : jetons GitHub, clés privées, adresses e-mail personnelles, chemins C:\Users\…, adresses IP publiques,
# webhooks Discord, identifiants Discord, sous-domaines Cloudflare réels, tunnels trycloudflare. Et l'e-mail de l'auteur.
# En cas d'alerte : retirer la donnée. Si c'était un secret déjà commité : le RÉVOQUER d'abord (voir docs\PUBLICATION.md).
param([switch]$Tout, [switch]$Installer)

$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$self = "tools/verifier-avant-commit.ps1"

if ($Installer) {
    $hook = Join-Path $repo ".git\hooks\pre-commit"
    "#!/bin/sh`npowershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/verifier-avant-commit.ps1`n" | Set-Content -Path $hook -Encoding Ascii -NoNewline
    Write-Host "Contrôle installé : il se lancera avant chaque commit." -ForegroundColor Green
    return
}

$rules = @(
    @{ Name = "jeton GitHub"; Pattern = 'github_pat_[A-Za-z0-9_]{20,}|gh[pousr]_[A-Za-z0-9]{30,}' },
    @{ Name = "clé privée"; Pattern = '-----BEGIN [A-Z ]*PRIVATE KEY-----' },
    @{ Name = "mot de passe en clair"; Pattern = '(?i)(password|mot_de_passe|motdepasse)\s*[:=]\s*["''][^"'']{4,}' },
    @{ Name = "e-mail personnel"; Pattern = '(?i)[a-z0-9._%+-]+@(gmail|googlemail|hotmail|outlook|live|msn|yahoo|icloud|me|proton|protonmail|orange|free|sfr|laposte|wanadoo|gmx)\.[a-z]{2,}' },
    @{ Name = "chemin de profil Windows"; Pattern = '(?i)c:[\\/]+users[\\/]+(?!public\b)[a-z0-9._ -]+' },
    @{ Name = "webhook Discord"; Pattern = '(?i)discord(app)?\.com/api/webhooks/\d+' },
    @{ Name = "identifiant Discord"; Pattern = '(?<![0-9a-fA-F])\d{17,20}(?![0-9a-fA-F])' },
    @{ Name = "tunnel Cloudflare"; Pattern = '(?i)[a-z0-9-]+\.trycloudflare\.com' },
    @{ Name = "sous-domaine Cloudflare réel"; Pattern = '(?i)\.(?!A_REMPLIR\.|xxx\.|abc\.|example\.|exemple\.|ton-sous-domaine)[a-z0-9-]+\.workers\.dev' },
    @{ Name = "adresse IP publique"; Pattern = '\b(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\b'; Ip = $true }
)

function Test-PublicIp([int[]]$o) {
    if ($o | Where-Object { $_ -gt 255 }) { return $false }               # pas une IP (ex. version 999.1.1.1)
    if ($o[0] -in 0, 10, 127, 255) { return $false }
    if ($o[0] -eq 172 -and $o[1] -ge 16 -and $o[1] -le 31) { return $false }
    if ($o[0] -eq 192 -and $o[1] -eq 168) { return $false }
    if ($o[0] -eq 169 -and $o[1] -eq 254) { return $false }
    if ($o[0] -eq 100 -and $o[1] -ge 64 -and $o[1] -le 127) { return $false }
    if ($o[0] -ge 224) { return $false }
    if (($o -join ".") -in "1.2.3.4", "8.8.8.8", "1.1.1.1") { return $false } # exemples connus
    return $true
}

# Lignes à contrôler : ajoutées au commit, ou tous les fichiers suivis.
$lines = New-Object Collections.Generic.List[object]
if ($Tout) {
    foreach ($file in (& git -C $repo ls-files)) {
        if ($file -eq $self -or $file -match '\.(ico|png|jpg|otf|ttf|dll|exe|zip)$') { continue }
        $n = 0
        foreach ($l in [IO.File]::ReadAllLines((Join-Path $repo $file))) { $n++; $lines.Add(@{ File = $file; Line = $n; Text = $l }) }
    }
} else {
    $current = ""
    foreach ($l in (& git -C $repo diff --cached -U0 --no-color)) {
        if ($l -match '^\+\+\+ b/(.*)$') { $current = $Matches[1]; continue }
        if ($current -eq $self -or $current -match '\.(ico|png|jpg|otf|ttf)$') { continue }
        if ($l -match '^\+(?!\+\+)') { $lines.Add(@{ File = $current; Line = "+"; Text = $l.Substring(1) }) }
    }
}

$found = New-Object Collections.Generic.List[string]
foreach ($entry in $lines) {
    foreach ($rule in $rules) {
        foreach ($m in [regex]::Matches($entry.Text, $rule.Pattern)) {
            if ($rule.Ip -and -not (Test-PublicIp ([int[]]($m.Groups[1..4] | ForEach-Object { [int]$_.Value })))) { continue }
            $shown = if ($m.Value.Length -gt 12) { $m.Value.Substring(0, 6) + "…" } else { $m.Value }  # jamais un secret en entier à l'écran
            $found.Add("  $($entry.File):$($entry.Line)  $($rule.Name) ($shown)")
        }
    }
}

# L'auteur des commits : l'adresse « noreply » de GitHub, jamais un e-mail personnel.
$author = (& git -C $repo config user.email)
if ($author -notmatch '@users\.noreply\.github\.com$') {
    $found.Add("  git config user.email n'est pas une adresse @users.noreply.github.com : tes commits publieraient ton e-mail.")
}

if ($found.Count -gt 0) {
    Write-Host "Données sensibles possibles, rien n'est commité :" -ForegroundColor Red
    $found | ForEach-Object { Write-Host $_ }
    Write-Host "Retire-les (ou, si c'est un faux positif évident, commite avec --no-verify après l'avoir relu)." -ForegroundColor Yellow
    exit 1
}
Write-Host "Contrôle avant commit : rien de sensible." -ForegroundColor Green
