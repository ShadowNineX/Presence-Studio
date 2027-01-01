#Requires -Version 7.5
using namespace System.Security.Cryptography
using namespace System.Security.Cryptography.X509Certificates

param(
    [Parameter(Mandatory)] [string] $Package,
    [Parameter(Mandatory)] [string] $SignTool,
    [Parameter(Mandatory)] [string] $ExpectedSha256
)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_EVENT_NAME -cne 'push' -or $env:GITHUB_REF_TYPE -cne 'tag') {
    throw 'Signing is reserved for tagged release builds on GitHub Actions.'
}
if (-not $env:PRESENCE_STUDIO_PUBLISHER -or -not $env:PRESENCE_STUDIO_SIGNING_PFX_BASE64 -or
    -not $env:PRESENCE_STUDIO_SIGNING_PFX_PASSWORD) {
    throw 'Configure the publisher variable and both signing secrets before publishing a tag.'
}
if ((Get-FileHash -LiteralPath $Package -Algorithm SHA256).Hash -ne $ExpectedSha256) {
    throw 'The MSIX changed between packaging and signing.'
}

# Keep the password and key out of command lines, child processes, files and certificate stores.
try {
    $bytes = [Convert]::FromBase64String($env:PRESENCE_STUDIO_SIGNING_PFX_BASE64)
    $certificate = [X509CertificateLoader]::LoadPkcs12(
        $bytes, $env:PRESENCE_STUDIO_SIGNING_PFX_PASSWORD, [X509KeyStorageFlags]::EphemeralKeySet, $null)
} catch {
    throw 'Could not load the release certificate.'
} finally {
    $env:PRESENCE_STUDIO_SIGNING_PFX_BASE64 = $null
    $env:PRESENCE_STUDIO_SIGNING_PFX_PASSWORD = $null
    if ($bytes) { [Array]::Clear($bytes) }
}

try {
    if ($certificate.Subject -cne $env:PRESENCE_STUDIO_PUBLISHER) {
        throw 'The signing certificate must match PRESENCE_STUDIO_PUBLISHER.'
    }
    $rsa = [RSACertificateExtensions]::GetRSAPrivateKey($certificate)
    if (-not $rsa) { throw 'The release certificate needs an RSA private key.' }

    # Only the public certificate, digest and public signature go to the disposable runner.
    $directory = Split-Path -Parent $Package
    $publicCertificate = Join-Path $directory 'publisher.cer'
    [IO.File]::WriteAllBytes($publicCertificate, $certificate.RawData)
    & $SignTool sign /dg $directory /f $publicCertificate /fd SHA256 $Package
    if ($LASTEXITCODE -ne 0) { throw 'SignTool could not prepare the MSIX digest.' }

    $digest = [Convert]::FromBase64String([IO.File]::ReadAllText("$Package.dig"))
    $signature = $rsa.SignHash($digest, [HashAlgorithmName]::SHA256, [RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllText("$Package.dig.signed", [Convert]::ToBase64String($signature))
} finally {
    if ($rsa) { $rsa.Dispose() }
    $certificate.Dispose()
}

# /di takes its algorithm from /dg and rejects both /fd and /td. Untimestamped MSIX
# releases must be replaced before the signing certificate expires.
& $SignTool sign /fdws /di $directory $Package
if ($LASTEXITCODE -ne 0) { throw 'SignTool could not embed the signature.' }
& $SignTool verify /pa /all $Package
if ($LASTEXITCODE -ne 0) { throw 'Windows could not verify the signed MSIX.' }

$sha256 = (Get-FileHash -LiteralPath $Package -Algorithm SHA256).Hash.ToLowerInvariant()
"sha256=$sha256" >> $env:GITHUB_OUTPUT
