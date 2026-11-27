# Crée la clé de signature des mises à jour de MKW Online, UNE SEULE FOIS, sur le PC qui publie.
#   powershell -ExecutionPolicy Bypass -File tools\nouvelle-cle-signature.ps1
#
# - La clé PRIVÉE reste dans le magasin de Windows de ce PC (Cert:\CurrentUser\My), NON EXPORTABLE :
#   elle ne peut pas être copiée, même par erreur. Windows demande de choisir un MOT DE PASSE (fenêtre « Sécurité Windows »),
#   puis le redemande à chaque signature. À noter dans le gestionnaire de mots de passe, jamais dans un fichier.
# - La clé PUBLIQUE est écrite dans tools\update-public-key.txt : elle est publique, elle va dans git et dans l'exe.
#
# À ne refaire QUE si la clé est perdue ou compromise : les copies déjà distribuées ne feront pas confiance
# à une nouvelle clé, il faudra redonner l'outil à chaque joueur (voir docs\PUBLICATION.md, « Incidents »).
param([switch]$Remplacer)

$ErrorActionPreference = "Stop"
$subject = "CN=MKW Online Updates"
$keyFile = Join-Path $PSScriptRoot "update-public-key.txt"

$existing = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq $subject)
if (($existing.Count -gt 0 -or (Test-Path $keyFile)) -and -not $Remplacer) {
    throw "Une clé de signature existe déjà (magasin Windows ou $keyFile). Ne la remplace que si elle est perdue ou compromise : relance avec -Remplacer."
}

Write-Host "Windows va demander un mot de passe pour protéger la clé (fenêtre « Sécurité Windows »)." -ForegroundColor Cyan
$cert = New-SelfSignedCertificate -Type Custom -Subject $subject -FriendlyName "MKW Online : signature des mises à jour" `
    -KeyAlgorithm ECDSA_nistP256 -CurveExport CurveName -KeyUsage DigitalSignature `
    -KeyExportPolicy NonExportable -KeyProtection ProtectHigh `
    -Provider "Microsoft Software Key Storage Provider" `
    -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(15)

# Clé publique au format SubjectPublicKeyInfo (DER) : en-tête fixe d'une clé P-256, puis le point 04||X||Y.
$point = $cert.PublicKey.EncodedKeyValue.RawData
if ($point.Length -ne 65 -or $point[0] -ne 4) { throw "Clé publique inattendue." }
$prefix = [byte[]](0x30,0x59,0x30,0x13,0x06,0x07,0x2a,0x86,0x48,0xce,0x3d,0x02,0x01,0x06,0x08,0x2a,0x86,0x48,0xce,0x3d,0x03,0x01,0x07,0x03,0x42,0x00)
[IO.File]::WriteAllText($keyFile, [Convert]::ToBase64String($prefix + $point) + "`n")

Write-Host ""
Write-Host "Clé créée (empreinte du certificat : $($cert.Thumbprint))." -ForegroundColor Green
Write-Host "Clé publique écrite dans $keyFile : à commiter."
if ($existing.Count -gt 0) {
    Write-Host "L'ancienne clé est toujours dans le magasin Windows. Supprime-la toi-même quand tu es sûr (certmgr.msc > Personnel > Certificats)." -ForegroundColor Yellow
}
