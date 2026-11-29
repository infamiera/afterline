param([Parameter(Mandatory)][string]$Version)
# Prints the release notes for one version: its section from CHANGELOG.md under a heading. Fails when the section is missing.
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$lines=Get-Content -LiteralPath (Join-Path $repo 'CHANGELOG.md') -Encoding UTF8
$section=New-Object System.Collections.Generic.List[string]
$inside=$false
foreach($line in $lines){
    if($line -match '^## '){
        if($inside){break}
        $title=($line.Substring(3).Trim() -split ' ')[0].Trim('[',']')
        $inside=($title -eq $Version)
        continue
    }
    if($inside){$section.Add($line)}
}
$text=($section -join "`n").Trim()
if($text.Length -eq 0){throw "CHANGELOG.md has no section for $Version."}
"# Afterline $Version`n`n$text`n"
