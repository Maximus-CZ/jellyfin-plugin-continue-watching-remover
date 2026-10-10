# Builds the plugin and packs the release zip that manifest.json points to.
# Usage: ./build.ps1   (needs the .NET 10 SDK; set $env:DOTNET to use a dotnet that is not on PATH)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dotnet = if ($env:DOTNET) { $env:DOTNET } else { 'dotnet' }

$meta = Get-Content "$root/meta.json" -Raw | ConvertFrom-Json
$version = $meta.version
$out = "$root/artifacts/publish"
$zip = "$root/artifacts/continue-watching-remover_$version.zip"

Remove-Item -Recurse -Force "$root/artifacts" -ErrorAction SilentlyContinue
& $dotnet publish "$root/src/Jellyfin.Plugin.ContinueWatchingRemover.csproj" -c Release -o $out -p:Version=$version
if ($LASTEXITCODE -ne 0) { throw "build failed" }

$stage = "$root/artifacts/stage"
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item "$out/Jellyfin.Plugin.ContinueWatchingRemover.dll", "$root/meta.json" $stage
Compress-Archive -Path "$stage/*" -DestinationPath $zip

$md5 = (Get-FileHash $zip -Algorithm MD5).Hash.ToLower()
Write-Output "zip:      $zip"
Write-Output "checksum: $md5"
