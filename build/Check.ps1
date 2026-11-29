param([Parameter(Mandatory)][string]$PackageFolder,[Parameter(Mandatory)][string]$EvidenceFolder)
$ErrorActionPreference='Stop'
$package=[IO.Path]::GetFullPath($PackageFolder)
$evidence=[IO.Path]::GetFullPath($EvidenceFolder)
if(Test-Path -LiteralPath $evidence){throw 'Evidence folder must be new.'}
New-Item -ItemType Directory -Path $evidence|Out-Null
# This generated console program tests Studio launch without opening the real editor.
$stub=Join-Path $evidence 'StubSource'
New-Item -ItemType Directory -Path $stub|Out-Null
[IO.File]::WriteAllText((Join-Path $stub 'Stub.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0</TargetFramework><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained><AssemblyName>Afterline Studio</AssemblyName><DebugType>None</DebugType></PropertyGroup></Project>')
[IO.File]::WriteAllText((Join-Path $stub 'Program.cs'),'System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory,"Studio-launch-marker.txt"),"synthetic");')
dotnet publish (Join-Path $stub 'Stub.csproj') -c Release -o (Join-Path $evidence 'NativeChild/Studio')
if($LASTEXITCODE -ne 0){throw 'Native launch fixture failed to build.'}
$results=@()
foreach($group in @('Capture','Studio')){
    $modes=if($group -eq 'Capture'){@('profile','self','self-fail')}else{@('self','workspace','validation','startup','startup-close','saveclean')}
    $exe=if($group -eq 'Capture'){Join-Path $package 'Afterline.exe'}else{Join-Path $package 'Studio/Afterline Studio.exe'}
    foreach($mode in $modes){
        $root=Join-Path $evidence "$group-$mode"
        if(Test-Path -LiteralPath $root){throw 'Probe root already exists.'}
        $flag=if($group -eq 'Capture'){'--private-'+$mode+'-test'}else{'--studio-'+$mode+'-test'}
        if($mode -eq 'self-fail'){$flag='--private-self-test-fail'}
        $owned=Start-Process -FilePath $exe -ArgumentList @($flag,('"'+$root+'"')) -PassThru -WindowStyle Hidden
        if(-not $owned.WaitForExit(180000)){$owned.Kill();throw "Owned $group/$mode fixture timed out."}
        [IO.File]::WriteAllText((Join-Path $root 'ExitCode.txt'),[string]$owned.ExitCode)
        if($owned.ExitCode -ne 0){Write-Output "Exit code $($owned.ExitCode)";foreach($note in Get-ChildItem -LiteralPath $root -Filter *.txt -ErrorAction SilentlyContinue){Write-Output "== $($note.Name)";Get-Content -LiteralPath $note.FullName -TotalCount 20};throw "$group/$mode failed; inspect $root"}
        $results += [pscustomobject]@{Group=$group;Mode=$mode;ExitCode=$owned.ExitCode}
        $results|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $evidence 'Results.json') -Encoding utf8
        Write-Output "$group/$mode PASS"
    }
}
$guard=Join-Path $evidence 'ExistingRoot'
New-Item -ItemType Directory -Path $guard|Out-Null
[IO.File]::WriteAllText((Join-Path $guard 'sentinel.txt'),'retained')
$owned=Start-Process -FilePath (Join-Path $package 'Studio/Afterline Studio.exe') -ArgumentList @('--studio-workspace-test',('"'+$guard+'"')) -PassThru -WindowStyle Hidden
if(-not $owned.WaitForExit(10000)){$owned.Kill();throw 'Owned root-guard fixture timed out.'}
if($owned.ExitCode -ne 2 -or (Get-Content -LiteralPath (Join-Path $guard 'sentinel.txt') -Raw) -ne 'retained'){throw 'Existing-root guard failed.'}
[IO.File]::WriteAllText((Join-Path $evidence 'Guard.txt'),'PASS')
