param([Parameter(Mandatory)][string]$PackageFolder)
# Tidies a published package: each exe stays on top, everything else moves into an "app" subfolder.
# The exe's embedded path to its dll is patched to app\<name>.dll (the .NET host then starts the program from there).
$ErrorActionPreference='Stop'
function Move-ToApp([string]$folder,[string]$stem,[string[]]$keep){
    $exe=Join-Path $folder "$stem.exe"
    if(-not(Test-Path -LiteralPath $exe)){throw "Missing $exe"}
    $app=Join-Path $folder 'app'
    if(Test-Path -LiteralPath $app){throw "Already tidied: $app"}
    New-Item -ItemType Directory -Path $app|Out-Null
    foreach($item in Get-ChildItem -LiteralPath $folder -Force){
        if($item.FullName -eq $app -or $item.FullName -eq $exe -or $keep -contains $item.Name){continue}
        Move-Item -LiteralPath $item.FullName -Destination $app
    }
    $bytes=[IO.File]::ReadAllBytes($exe)
    $old=[Text.Encoding]::UTF8.GetBytes("$stem.dll")
    $hits=@()
    for($i=1;$i -lt $bytes.Length-$old.Length-1;$i++){
        if($bytes[$i] -ne $old[0] -or $bytes[$i-1] -ne 0 -or $bytes[$i+$old.Length] -ne 0){continue}
        $same=$true
        for($j=1;$j -lt $old.Length;$j++){if($bytes[$i+$j] -ne $old[$j]){$same=$false;break}}
        if($same){$hits+=$i}
    }
    if($hits.Count -ne 1){throw "Expected one dll path placeholder in $exe, found $($hits.Count)."}
    $new=[Text.Encoding]::UTF8.GetBytes("app\$stem.dll")
    for($k=0;$k -lt 1024;$k++){$bytes[$hits[0]+$k]=if($k -lt $new.Length){$new[$k]}else{0}}
    [IO.File]::WriteAllBytes($exe,$bytes)
    if(-not(Test-Path -LiteralPath (Join-Path $app "$stem.dll"))){throw "Missing app\$stem.dll"}
}
$root=[IO.Path]::GetFullPath($PackageFolder)
Move-ToApp (Join-Path $root 'Studio') 'Afterline Studio' @()
Move-ToApp $root 'Afterline' @('Studio')
Write-Output "Tidied $root"
