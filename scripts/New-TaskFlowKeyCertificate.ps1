#Requires -Version 7.2
# Run locally once. Keep this certificate and its password for future deployments.
param(
    [string] $Directory = (Join-Path $HOME 'TaskFlow-private'),
    [SecureString] $Password = (Read-Host 'New Data Protection certificate password' -AsSecureString)
)

$ErrorActionPreference = 'Stop'
if ($Password.Length -lt 24) { throw 'Use a unique password of at least 24 characters from a password manager.' }
$folder = [IO.Directory]::CreateDirectory($Directory)
$path = Join-Path $folder.FullName 'taskflow.pfx'
$rsa = [Security.Cryptography.RSA]::Create(3072)
try {
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=TaskFlow Data Protection', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $now = [DateTimeOffset]::UtcNow
    $certificate = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddYears(5))
    $bytes = $certificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password)
    $file = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
    $file.Write($bytes, 0, $bytes.Length)
}
finally {
    if ($file) { $file.Dispose() }
    if ($certificate) { $certificate.Dispose() }
    $rsa.Dispose()
}
Write-Output "Save a secure backup of $path and upload it to /private/certs/ on MonsterASP."
