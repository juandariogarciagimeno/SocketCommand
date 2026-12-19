$ErrorActionPreference = 'Stop'

function New-ExampleIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [string] $ProjectPath
    )

    $certificateDirectory = Join-Path $ProjectPath 'certificates'
    New-Item -ItemType Directory -Path $certificateDirectory -Force | Out-Null
    $certificatePath = Join-Path $certificateDirectory 'peer.pfx'

    $rsa = [System.Security.Cryptography.RSA]::Create()
    $rsa.KeySize = 2048
    $certificate = $null
    try {
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=localhost',
            $rsa,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)

        $request.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false, $false, 0, $true))
        $keyUsage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature -bor
            [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyEncipherment
        $request.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new($keyUsage, $true))

        $extendedUsages = [System.Security.Cryptography.OidCollection]::new()
        $null = $extendedUsages.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
        $null = $extendedUsages.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.2'))
        $request.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($extendedUsages, $true))

        $subjectAlternativeNames = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $subjectAlternativeNames.AddDnsName('localhost')
        $request.CertificateExtensions.Add($subjectAlternativeNames.Build())

        $notBefore = [DateTimeOffset]::UtcNow.AddMinutes(-5)
        $notAfter = [DateTimeOffset]::UtcNow.AddYears(1)
        $certificate = $request.CreateSelfSigned($notBefore, $notAfter)
        $password = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
        $certificateBytes = $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password)
        try {
            [System.IO.File]::WriteAllBytes($certificatePath, $certificateBytes)
        }
        finally {
            [Array]::Clear($certificateBytes, 0, $certificateBytes.Length)
        }

        return [pscustomobject]@{
            CertificatePath = $certificatePath
            Password = $password
            Thumbprint = $certificate.GetCertHashString([System.Security.Cryptography.HashAlgorithmName]::SHA256)
        }
    }
    finally {
        if ($certificate) { $certificate.Dispose() }
        $rsa.Dispose()
    }
}

function Write-LocalTlsSettings {
    param(
        [Parameter(Mandatory = $true)] [string] $ProjectPath,
        [Parameter(Mandatory = $true)] [string] $Password,
        [Parameter(Mandatory = $true)] [string] $TrustedPeerThumbprint
    )

    $settings = [ordered]@{
        SocketCommand = [ordered]@{
            TlsEnabled = $true
            TlsCertificatePath = 'certificates/peer.pfx'
            TlsCertificatePassword = $Password
            TrustedPeerCertificateThumbprints = @($TrustedPeerThumbprint)
        }
    }

    $localSettingsPath = Join-Path $ProjectPath 'appsettings.Local.json'
    $json = ConvertTo-Json -InputObject $settings -Depth 5
    Set-Content -LiteralPath $localSettingsPath -Value $json -Encoding utf8
}

$console1Path = Join-Path $PSScriptRoot 'SocketCommand.Console'
$console2Path = Join-Path $PSScriptRoot 'SocketCommand.Console2'
$console1Identity = New-ExampleIdentity -ProjectPath $console1Path
$console2Identity = New-ExampleIdentity -ProjectPath $console2Path

Write-LocalTlsSettings -ProjectPath $console1Path -Password $console1Identity.Password -TrustedPeerThumbprint $console2Identity.Thumbprint
Write-LocalTlsSettings -ProjectPath $console2Path -Password $console2Identity.Password -TrustedPeerThumbprint $console1Identity.Thumbprint

Write-Host 'Generated separate self-signed peer certificates and local TLS settings.'
Write-Host 'The PFX files and appsettings.Local.json are ignored by Git.'
Write-Host 'Build and run both console examples after generating these files.'
