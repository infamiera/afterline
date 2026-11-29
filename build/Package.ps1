param([Parameter(Mandatory)][string]$PackageFolder,[Parameter(Mandatory)][string]$EvidenceFolder,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$folder=[IO.Path]::GetFullPath($PackageFolder)
$evidence=[IO.Path]::GetFullPath($EvidenceFolder)
$out=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $out){throw 'Archive destination must be new.'}
$checks=@(Get-Content -LiteralPath (Join-Path $evidence 'Results.json') -Raw|ConvertFrom-Json)
if($checks.Count -ne 9 -or @($checks|Where-Object ExitCode -ne 0).Count -or (Get-Content -LiteralPath (Join-Path $evidence 'Guard.txt') -Raw) -ne 'PASS'){throw 'Package checks incomplete.'}
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $folder 'Afterline.exe')).ProductVersion
if((Split-Path $folder -Leaf) -ne "Afterline-$version-Windows-x64"){throw 'Package folder/version mismatch.'}
$files=@(Get-ChildItem -LiteralPath $folder -Recurse -File)
if(@($files|Where-Object {$_.Extension -in @('.pdb','.log','.cs','.csproj','.afterlineproj','.tmp') -or $_.Name -eq 'createdump.exe'}).Count){throw 'Private/generated payload found.'}
foreach($file in $files){
    if($file.Name -like 'Afterline*' -or $file.Extension -in @('.json','.md') -or $file.Name -eq 'LICENSE'){
        $bytes=[IO.File]::ReadAllBytes($file.FullName)
        foreach($encoding in @([Text.Encoding]::UTF8,[Text.Encoding]::Unicode)){
            $text=$encoding.GetString($bytes).Replace('C:\Users\x\','')
            if($text -match '(?i)C:\\Users\\|Documents[\\/]Codex|outputs[\\/]Afterline_Library|[A-Z0-9._%+-]+@(gmail|outlook|hotmail)\.com'){throw 'Personal path/email found in package.'}
        }
    }
}
$inventory=@($files|ForEach-Object{[pscustomobject]@{Path=[IO.Path]::GetRelativePath($folder,$_.FullName).Replace('\','/');SHA256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}})
$inventory|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $folder 'CHECKSUMS.json') -Encoding utf8
New-Item -ItemType Directory -Path $out|Out-Null
$zip=Join-Path $out "Afterline-$version-Windows-x64.zip"
Compress-Archive -LiteralPath $folder -DestinationPath $zip -CompressionLevel Optimal
$hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $out 'SHA256SUMS.txt'),"$hash  $(Split-Path $zip -Leaf)`n",[Text.UTF8Encoding]::new($false))
Write-Output "Created $(Split-Path $zip -Leaf)"
