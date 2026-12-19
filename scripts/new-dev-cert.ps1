<#
.SYNOPSIS  Creates a self-signed HTTPS certificate for the containerised FixItHub API and trusts it on this Windows machine.
.DESCRIPTION
  Writes certs/fixithub.pfx (private key, password-protected - never commit) and certs/fixithub.crt (public certificate).
  The certificate lists every host name / IP a client may use: localhost, 127.0.0.1, 10.0.2.2 (Android emulator -> host), the machine name and any -ExtraNames you pass (e.g. your LAN IP for a physical phone).
  Trust is added to the CurrentUser Root store; certificate validation is NEVER disabled in the app.
.EXAMPLE   ./scripts/new-dev-cert.ps1 -Password 'same-as-CERT_PASSWORD' -ExtraNames 192.168.1.20
#>
param(
  [Parameter(Mandatory)] [string] $Password,
  [string[]] $ExtraNames = @(),
  [switch] $SkipTrust
)
$ErrorActionPreference = 'Stop'
$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'certs'
New-Item -ItemType Directory -Force $out | Out-Null
$names = @('localhost', $env:COMPUTERNAME, 'api') + $ExtraNames
$san = ($names | ForEach-Object { if ($_ -match '^\d+\.\d+\.\d+\.\d+$') { "IPAddress=$_" } else { "DNS=$_" } }) + 'IPAddress=127.0.0.1' + 'IPAddress=10.0.2.2'
$cert = New-SelfSignedCertificate -Subject 'CN=FixItHub Dev API' -TextExtension @("2.5.29.17={text}$($san -join '&')", '2.5.29.19={text}CA=true', '2.5.29.37={text}1.3.6.1.5.5.7.3.1') `
  -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(1) -CertStoreLocation Cert:\CurrentUser\My
$secure = ConvertTo-SecureString $Password -AsPlainText -Force
Export-PfxCertificate -Cert $cert -FilePath (Join-Path $out 'fixithub.pfx') -Password $secure | Out-Null
Export-Certificate -Cert $cert -FilePath (Join-Path $out 'fixithub.cer') -Type CERT | Out-Null
# PEM copy for curl inside the container health check
$b64 = [Convert]::ToBase64String($cert.RawData, 'InsertLineBreaks')
Set-Content -Path (Join-Path $out 'fixithub.crt') -Value "-----BEGIN CERTIFICATE-----`n$b64`n-----END CERTIFICATE-----" -Encoding ascii
if (-not $SkipTrust) { Import-Certificate -FilePath (Join-Path $out 'fixithub.cer') -CertStoreLocation Cert:\CurrentUser\Root | Out-Null; Write-Host 'Certificate trusted for the current Windows user.' }
Remove-Item $cert.PSPath
Write-Host "Created $out\fixithub.pfx, fixithub.crt, fixithub.cer (SAN: $($san -join ', '))"
