# Build, uji, dan buat installer. Hasil: artifacts\LlamaLauncher-Setup-<versi>.exe
# (dengan -SelfContained: artifacts\LlamaLauncher-Setup-<versi>-SelfContained.exe)
# -SelfContained menyertakan runtime .NET (installer lebih besar, bisa dipasang di PC tanpa .NET 11).
# Ditandatangani otomatis bila ada sertifikat dari installer\new-signing-cert.ps1,
# atau pakai sertifikat lain di penyimpanan Windows lewat -CertThumbprint.
param([string]$Version = '1.0.3', [switch]$SelfContained, [string]$CertThumbprint)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
function Invoke-Step([scriptblock]$Command) { & $Command; if ($LASTEXITCODE -ne 0) { throw "Gagal (kode $LASTEXITCODE): $Command" } }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 tidak ditemukan.' }

if (-not $CertThumbprint) {
    $CertThumbprint = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.FriendlyName -eq 'Llama Launcher Code Signing' -and $_.NotAfter -gt (Get-Date) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1 -ExpandProperty Thumbprint
}
$signArgs = @()
if ($CertThumbprint) {
    $signtool = @("${env:ProgramFiles(x86)}\Microsoft SDKs\ClickOnce\SignTool\signtool.exe",
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe") |
        ForEach-Object { Get-Item $_ -ErrorAction SilentlyContinue } | Select-Object -Last 1 -ExpandProperty FullName
    if (-not $signtool) { throw 'signtool.exe tidak ditemukan (bagian dari Windows SDK).' }
    $signArgs = 'sign', '/sha1', $CertThumbprint, '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256'
} else { Write-Warning 'Tidak ada sertifikat: hasil build tidak ditandatangani.' }

Invoke-Step { dotnet run --project "$root\tests\LlamaLauncher.Tests" -c Release }
$suffix = if ($SelfContained) { '-SelfContained' } else { '' }
$publish = "$root\artifacts\publish$suffix"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
$self = $SelfContained.ToString().ToLower()
Invoke-Step { dotnet publish "$root\src\LlamaLauncher" -c Release -r win-x64 --self-contained $self -p:Version=$Version -p:DebugType=none -o $publish }
$isccArgs = '/Qp', "/DAppVersion=$Version", "/DSuffix=$suffix"
if ($signArgs) {
    Invoke-Step { & $signtool @signArgs "$publish\LlamaLauncher.exe" "$publish\LlamaLauncher.dll" }
    # Inno Setup menandatangani installer dan uninstaller; $q dan $f diganti oleh Inno.
    $isccArgs += '/DSign', ('/Ssigner=$q' + $signtool + '$q ' + ($signArgs -join ' ') + ' $f')
}
Invoke-Step { & $iscc @isccArgs "$root\installer\LlamaLauncher.iss" }
Get-Item "$root\artifacts\LlamaLauncher-Setup-$Version$suffix.exe" | Select-Object FullName, Length
