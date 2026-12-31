# Build, uji, dan buat installer. Hasil: artifacts\LlamaLauncher-Setup-<versi>.exe
# (dengan -SelfContained: artifacts\LlamaLauncher-Setup-<versi>-SelfContained.exe)
# -SelfContained menyertakan runtime .NET (installer lebih besar, bisa dipasang di PC tanpa .NET 11).
param([string]$Version = '1.0.1', [switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
function Invoke-Step([scriptblock]$Command) { & $Command; if ($LASTEXITCODE -ne 0) { throw "Gagal (kode $LASTEXITCODE): $Command" } }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 tidak ditemukan.' }

Invoke-Step { dotnet run --project "$root\tests\LlamaLauncher.Tests" -c Release }
$suffix = if ($SelfContained) { '-SelfContained' } else { '' }
$publish = "$root\artifacts\publish$suffix"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
$self = $SelfContained.ToString().ToLower()
Invoke-Step { dotnet publish "$root\src\LlamaLauncher" -c Release -r win-x64 --self-contained $self -p:Version=$Version -p:DebugType=none -o $publish }
Invoke-Step { & $iscc /Qp "/DAppVersion=$Version" "/DSuffix=$suffix" "$root\installer\LlamaLauncher.iss" }
Get-Item "$root\artifacts\LlamaLauncher-Setup-$Version$suffix.exe" | Select-Object FullName, Length
