# Builds a ready-to-run bot folder:
#   publish\OrgBot.exe            the core bot
#   publish\modules\<Module>\     one folder per add-on (delete a folder to remove that add-on)
param([string]$Out = "publish", [string]$Runtime = "")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$runtimeArgs = @()
if ($Runtime) { $runtimeArgs = @("-r", $Runtime, "--self-contained", "false") }

if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
dotnet publish src/OrgBot.Core -c Release -o $Out @runtimeArgs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
Get-ChildItem modules -Filter *.csproj -Recurse | ForEach-Object {
    dotnet publish $_.FullName -c Release -o (Join-Path $Out "modules/$($_.BaseName)") @runtimeArgs
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
Write-Host "Bot published to $Out. Configure $Out\appsettings.json (or ORGBOT_* environment variables), then run it from that folder."
