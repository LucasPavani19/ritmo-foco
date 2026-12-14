#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Makensis = 'makensis.exe',
    [string]$Aplicativo = (Join-Path $PSScriptRoot 'RitmoFoco.exe'),
    [string]$Destino = (Join-Path $PSScriptRoot 'dist')
)
$ErrorActionPreference = 'Stop'
$compiler = (Get-Command $Makensis -CommandType Application).Source
$app = (Resolve-Path -LiteralPath $Aplicativo).Path
$version = (Get-Item -LiteralPath $app).VersionInfo.FileVersion
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Versao do executavel invalida.' }
$shortVersion = (Get-Item -LiteralPath $app).VersionInfo.ProductVersion
if ($shortVersion -notmatch '\A[0-9]+\.[0-9]+\.[0-9]+(-[a-z0-9.]+)?\z') { throw 'Versao do produto invalida.' }
$hash = (Get-FileHash -LiteralPath $app -Algorithm SHA256).Hash
$folder = (New-Item -ItemType Directory -Path $Destino -Force).FullName
$setup = Join-Path $folder "RitmoFoco-$shortVersion-Setup.exe"
$installerSource = Join-Path $PSScriptRoot 'RitmoFoco.nsi'
& $compiler '/INPUTCHARSET' 'UTF8' "/DAPP_BINARY=$app" "/DAPP_SHA256=$hash" "/DAPP_VERSION=$version" "/DPRODUCT_VERSION=$shortVersion" "/DOUT_FILE=$setup" $installerSource
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar o instalador.' }
$digest = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
[IO.File]::WriteAllText((Join-Path $folder 'SHA256SUMS.txt'), $digest + '  ' + [IO.Path]::GetFileName($setup) + [Environment]::NewLine, [Text.Encoding]::ASCII)
Get-Item -LiteralPath $setup
