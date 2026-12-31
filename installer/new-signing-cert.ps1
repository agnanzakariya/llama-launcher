# Membuat sertifikat self-signed untuk menandatangani Llama Launcher.
# Kunci privat disimpan di penyimpanan sertifikat Windows pengguna ini dan tidak bisa diekspor.
param([Parameter(Mandatory)][string]$Publisher, [int]$Years = 5)
$ErrorActionPreference = 'Stop'
$name = 'Llama Launcher Code Signing'   # dicari oleh build.ps1
$old = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.FriendlyName -eq $name -and $_.NotAfter -gt (Get-Date) })
if ($old) { "Sudah ada: $($old[0].Subject) $($old[0].Thumbprint)"; return }
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=$Publisher" -FriendlyName $name `
    -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears($Years)
"Dibuat: $($cert.Subject) $($cert.Thumbprint) berlaku sampai $($cert.NotAfter)"
