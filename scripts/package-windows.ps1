param(
    [string]$ActivationManifest,
    [string]$InnoCompiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -and $PSVersionTable.PSVersion.Major -ge 6) { throw 'Run this script on Windows.' }
$repo = Split-Path -Parent $PSScriptRoot
if (-not $ActivationManifest) {
    if (-not (Test-Path -LiteralPath $InnoCompiler)) { throw 'Install Inno Setup 6.' }
    $stageRoot = Join-Path $repo 'artifacts/.staging'
    New-Item -ItemType Directory -Force $stageRoot | Out-Null
    $output = Join-Path $stageRoot ('windows-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $output | Out-Null
    $desktop = Join-Path $output 'desktop'
    try {
    $version = (& python (Join-Path $repo 'scripts/desktop_release.py') version).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the app version.' }
    & dotnet publish (Join-Path $repo 'src/HisabPro.Desktop/HisabPro.Desktop.csproj') -c Release -r win-x64 --self-contained true --disable-build-servers -m:1 '-p:UseSharedCompilation=false' -o $desktop
    if ($LASTEXITCODE -ne 0) { throw 'Windows publish failed.' }
    & $InnoCompiler "/DPublishDir=$desktop" "/DSetupOutputDir=$output" "/DAppVersion=$version" (Join-Path $repo 'installer/windows/HisabProUniversal.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Windows setup compilation failed.' }
    & python (Join-Path $repo 'scripts/desktop_release.py') record --platform windows --runtime win-x64 --file (Join-Path $output 'HisabERP-Setup-x64.exe') --directory $output
    if ($LASTEXITCODE -ne 0) { throw 'Windows package validation failed.' }
    & python (Join-Path $repo 'scripts/desktop_release.py') promote --staged $output --destination (Join-Path $repo 'artifacts/windows/universal')
    if ($LASTEXITCODE -ne 0) { throw 'Windows package promotion failed.' }
    Write-Output "Universal installer: $repo/artifacts/windows/universal/HisabERP-Setup-x64.exe"
    } finally {
        if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
    }
    exit 0
}
$manifestPath = (Resolve-Path -LiteralPath $ActivationManifest).Path
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$activationId = [string]$manifest.activationId
$server = $null
$reference = [Guid]::Empty
if (-not [Guid]::TryParseExact($activationId, 'N', [ref]$reference) -or
    -not [Uri]::TryCreate([string]$manifest.serverUrl, [UriKind]::Absolute, [ref]$server) -or
    $server.Scheme -ne 'https' -or $server.UserInfo -or $server.Query -or $server.Fragment -or $server.AbsolutePath -ne '/' -or
    ($manifest.activationPath -and $manifest.activationPath -notin @('/v1/activate', '/api/hisabpro/activate'))) {
    throw 'Supply the public activation manifest created by the activation host.'
}
if (-not (Test-Path -LiteralPath $InnoCompiler)) { throw 'Install Inno Setup 6 from jrsoftware.org or pass -InnoCompiler.' }
$output = Join-Path $repo "artifacts/windows/$activationId"
$desktop = Join-Path $output 'desktop'
$helper = Join-Path $output 'activation-helper'
[xml]$project = Get-Content (Join-Path $repo 'src/HisabPro.Desktop/HisabPro.Desktop.csproj')
$version = [string]$project.Project.PropertyGroup.Version
foreach ($entry in @(@('src/HisabPro.Desktop/HisabPro.Desktop.csproj', $desktop), @('tools/HisabPro.Activate/HisabPro.Activate.csproj', $helper))) {
    & dotnet publish (Join-Path $repo $entry[0]) -c Release -r win-x64 --self-contained true --disable-build-servers -m:1 `
        '-p:UseSharedCompilation=false' "-p:IntermediateOutputPath=obj/activation-$activationId/" `
        "-p:HisabProActivationManifest=$manifestPath" -o $entry[1]
    if ($LASTEXITCODE -ne 0) { throw "Windows publish failed: $($entry[0])" }
}
& $InnoCompiler "/DPublishDir=$desktop" "/DHelperDir=$helper" "/DSetupOutputDir=$output" `
    "/DAppVersion=$version" "/DActivationId=$activationId" (Join-Path $repo 'installer/windows/HisabPro.iss')
if ($LASTEXITCODE -ne 0) { throw 'Windows installer compilation failed.' }
Write-Output "Customer installer: $output/HisabERP-Setup-$activationId.exe"
Write-Output 'Send the five-digit code separately. Never include signing keys or the activation ledger.'
