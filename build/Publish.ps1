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
foreach($item in @(@('Afterline.Private',$folder),@('Afterline.Studio',(Join-Path $folder 'Studio')))){
    dotnet publish (Join-Path $repo "src/$($item[0])/$($item[0]).csproj") -c Release -r win-x64 --self-contained true -o $item[1]
    if($LASTEXITCODE -ne 0){throw "Publish failed: $($item[0])"}
}
Get-ChildItem -LiteralPath $folder -Recurse -File -Filter createdump.exe|Remove-Item
& (Join-Path $PSScriptRoot 'Layout.ps1') -PackageFolder $folder
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $folder
[IO.File]::WriteAllText((Join-Path $folder 'START_HERE.md'),"# Afterline $version`n`nExtract the entire ZIP into a writable folder, run Afterline.exe and follow setup. Keep the app and Studio folders and all included files together. Settings > Updates checks for updates only when requested. The application is not code-signed. Official downloads: https://github.com/infamiera/afterline/releases`n",[Text.UTF8Encoding]::new($false))
foreach($exe in @('Afterline.exe','Studio/Afterline Studio.exe')){
    if([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $folder $exe)).ProductVersion -ne $version){throw 'Published version mismatch.'}
}
if(@(Get-ChildItem -LiteralPath (Join-Path $folder 'Studio/app') -Directory).Count){throw 'Unexpected Studio subfolders.'}
Write-Output "Published $version to $folder"
