param([Parameter(Mandatory=$true)][string]$CertificateThumbprint)
$ErrorActionPreference = 'Stop'
$certificate = Get-Item -LiteralPath ('Cert:\CurrentUser\My\' + $CertificateThumbprint)
if (-not $certificate.HasPrivateKey) { throw 'This certificate has no accessible private key.' }
if ($certificate.NotAfter -le (Get-Date)) { throw 'This certificate has expired.' }
$chain = [System.Security.Cryptography.X509Certificates.X509Chain]::new()
try {
    if (-not $chain.Build($certificate)) { throw 'The certificate does not have a valid trusted chain. No trust settings were changed.' }
} finally { $chain.Dispose() }
$codeSigningOid = '1.3.6.1.5.5.7.3.3'
if (-not ($certificate.EnhancedKeyUsageList | Where-Object { $_.ObjectId.Value -eq $codeSigningOid })) {
    throw 'A code-signing certificate is required.'
}
$exe = Join-Path $PSScriptRoot 'NeonDeck.exe'
$result = Set-AuthenticodeSignature -LiteralPath $exe -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com'
if ($result.Status -ne 'Valid') { throw ('Signature verification failed: ' + $result.StatusMessage) }
$result | Select-Object Status,StatusMessage
