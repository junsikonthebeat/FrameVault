[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$repoRoot=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$msbuild=Join-Path $env:ProgramFiles 'Microsoft Visual Studio/18/Community/MSBuild/Current/Bin/MSBuild.exe'
if (-not (Test-Path -LiteralPath $msbuild)) { throw 'Visual Studio 2026 Community MSBuild is required.' }
$stage=Join-Path ([IO.Path]::GetTempPath()) ('FrameVault-Canon-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($stage) | Out-Null
$archive=Join-Path $stage 'source.tar'
# Recover the last application source without changing the portable repository layout.
& git -C $repoRoot archive -o $archive ea603ae src FrameVault.sln
if ($LASTEXITCODE) { throw 'Cannot recover the historical source commit.' }
& tar -xf $archive -C $stage
if ($LASTEXITCODE) { throw 'Cannot extract the source archive.' }
$main=Join-Path $stage 'src/FrameVault/MainWindow.xaml.cs'
[IO.File]::WriteAllText($main,([IO.File]::ReadAllText($main).Replace("`r`n","`n")),(New-Object Text.UTF8Encoding($false)))
& git -C $stage apply --check (Join-Path $PSScriptRoot 'MainWindow.patch')
if ($LASTEXITCODE) { throw 'UI patch does not match the historical source.' }
& git -C $stage apply (Join-Path $PSScriptRoot 'MainWindow.patch')
if ($LASTEXITCODE) { throw 'Cannot apply the camera information UI patch.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CameraMetadataReader.cs'),(Join-Path $PSScriptRoot 'ExifToolMetadataReader.cs') -Destination (Join-Path $stage 'src/FrameVault') -Force
& $msbuild (Join-Path $stage 'FrameVault.sln') /restore /t:Build /p:Configuration=Release '/p:Platform=Any CPU' /p:RuntimeIdentifier=win-x64 /p:SelfContained=true /p:UseSharedCompilation=false /m:1 /verbosity:minimal
if ($LASTEXITCODE) { throw "Build failed. Stage retained at $stage" }
$output=Join-Path $stage 'src/FrameVault/bin/Release/net10.0-windows10.0.19041.0/win-x64'
foreach ($name in @('FrameVault.exe','FrameVault.dll','App.xbf','MainWindow.xbf','FrameVault.pri')) {
    if (-not (Test-Path -LiteralPath (Join-Path $output $name))) { throw "Missing required build artifact: $name" }
}
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $output 'FrameVault.dll')).FileVersion
if ($version -ne '1.0.0.0') { throw "Unexpected version change: $version" }
Copy-Item -Path (Join-Path $output '*') -Destination (Join-Path $repoRoot 'app') -Recurse -Force
Copy-Item -LiteralPath (Join-Path $output 'FrameVault.pri') -Destination (Join-Path $repoRoot 'app/resources.pri') -Force
Write-Output "Updated portable app; version=$version; build stage=$stage"
