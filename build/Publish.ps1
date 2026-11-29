param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$destinationPath=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $destinationPath){throw 'Publish destination must be new.'}
[xml]$capture=Get-Content -LiteralPath (Join-Path $repo 'src/Afterline.Private/Afterline.Private.csproj')
[xml]$studio=Get-Content -LiteralPath (Join-Path $repo 'src/Afterline.Studio/Afterline.Studio.csproj')
$version=[string]$capture.Project.PropertyGroup.Version
if($version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or $studio.Project.PropertyGroup.Version -ne $version){throw 'Both projects must have the same stable version.'}
$folder=Join-Path $destinationPath "Afterline-$version-Windows-x64"
New-Item -ItemType Directory -Path $folder|Out-Null
foreach($item in @(@('Afterline.Private','Afterline.exe'),@('Afterline.Studio','Afterline Studio.exe'))){
    $temp=Join-Path $destinationPath "temp-$($item[0])"
    dotnet publish (Join-Path $repo "src/$($item[0])/$($item[0]).csproj") -c Release -r win-x64 --self-contained true -o $temp
    if($LASTEXITCODE -ne 0){throw "Publish failed: $($item[0])"}
    Copy-Item -LiteralPath (Join-Path $temp $item[1]) -Destination $folder
    Remove-Item -LiteralPath $temp -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $folder
[IO.File]::WriteAllText((Join-Path $folder 'START_HERE.md'),"# Afterline $version`n`nExtract the ZIP, then move both exe files (Afterline.exe and Afterline Studio.exe) to a folder where you want to keep them. Run Afterline.exe and follow setup. Keep the two exe files together so the Studio button works. Settings > Updates checks for updates only when requested. The application is not code-signed. Official downloads: https://github.com/infamiera/afterline/releases`n",[Text.UTF8Encoding]::new($false))
foreach($exe in @('Afterline.exe','Afterline Studio.exe')){
    if([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $folder $exe)).ProductVersion -ne $version){throw 'Published version mismatch.'}
}
if(@(Get-ChildItem -LiteralPath $folder -Directory).Count){throw 'Unexpected folders in the package.'}
Write-Output "Published $version to $folder"
