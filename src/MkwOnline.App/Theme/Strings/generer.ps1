# Génère un fichier de textes par langue (fr.xaml, en.xaml…) à partir de textes.tsv.
# textes.tsv : une ligne par texte, colonnes « clé », puis une par langue, séparées par des tabulations.
# Dans les textes, \n est un retour à la ligne. Lancer après chaque modification de textes.tsv :
#   powershell -ExecutionPolicy Bypass -File generer.ps1
$dir = $PSScriptRoot
$lines = [IO.File]::ReadAllLines((Join-Path $dir "textes.tsv"), [Text.Encoding]::UTF8) | Where-Object { $_.Trim() -ne "" }
$langs = $lines[0].Split("`t") | Select-Object -Skip 1
for ($c = 0; $c -lt $langs.Count; $c++) {
    $out = New-Object System.Text.StringBuilder
    [void]$out.AppendLine('<!-- Genere par generer.ps1 depuis textes.tsv : ne pas modifier a la main. -->')
    [void]$out.AppendLine('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"')
    [void]$out.AppendLine('                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"')
    [void]$out.AppendLine('                    xmlns:sys="clr-namespace:System;assembly=System.Runtime">')
    foreach ($line in $lines | Select-Object -Skip 1) {
        $cells = $line.Split("`t")
        $key = $cells[0]
        $value = if ($cells.Count -gt $c + 1) { $cells[$c + 1] } else { "" }
        if ([string]::IsNullOrWhiteSpace($value)) { continue }   # manquant : le français s'affiche
        $xml = [Security.SecurityElement]::Escape($value).Replace('\n', '&#x0a;')
        [void]$out.AppendLine("    <sys:String x:Key=`"S.$key`" xml:space=`"preserve`">$xml</sys:String>")
    }
    [void]$out.AppendLine('</ResourceDictionary>')
    [IO.File]::WriteAllText((Join-Path $dir "$($langs[$c]).xaml"), $out.ToString(), [Text.UTF8Encoding]::new($true))
}
"Langues : $($langs -join ', ') · $($lines.Count - 1) textes"
