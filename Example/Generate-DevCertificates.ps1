param(
    [switch] $TrustGeneratedCertificates
)

$ErrorActionPreference = 'Stop'

function Remove-PreviousExampleTrust {
    param([Parameter(Mandatory = $true)] [string] $ProjectPath)

    $settingsPath = Join-Path $ProjectPath 'appsettings.Local.json'
    if (-not (Test-Path -LiteralPath $settingsPath)) { return }

    $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    $certificatePath = Join-Path $ProjectPath $settings.SocketCommand.TlsCertificatePath
    if (-not (Test-Path -LiteralPath $certificatePath)) { return }

    $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $certificatePath,
        $settings.SocketCommand.TlsCertificatePassword)
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new(
        [System.Security.Cryptography.X509Certificates.StoreName]::Root,
        [System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $oldCertificates = $store.Certificates.Find(
            [System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint,
            $certificate.Thumbprint,
            $false)
        foreach ($oldCertificate in $oldCertificates) {
            $store.Remove($oldCertificate)
            $oldCertificate.Dispose()
        }
    }
    finally {
        $store.Close()
        $store.Dispose()
        $certificate.Dispose()
    }
}

function Add-ExampleCertificateToCurrentUserTrust {
    param([Parameter(Mandatory = $true)] [pscustomobject] $Identity)

    $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $Identity.CertificatePath,
        $Identity.Password)
    $publicCertificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certificate.RawData)
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new(
        [System.Security.Cryptography.X509Certificates.StoreName]::Root,
        [System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $existing = $store.Certificates.Find(
            [System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint,
            $publicCertificate.Thumbprint,
            $false)
        if ($existing.Count -eq 0) {
            $store.Add($publicCertificate)
        }
        else {
            $publicCertificate.Dispose()
        }
    }
    finally {
        $store.Close()
        $store.Dispose()
        $certificate.Dispose()
    }
}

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
        $subjectAlternativeNames.AddIpAddress([System.Net.IPAddress]::Loopback)
        $hostName = [System.Net.Dns]::GetHostName()
        $subjectAlternativeNames.AddDnsName($hostName)
        $hostAddresses = [System.Net.Dns]::GetHostAddresses($hostName) |
            Where-Object { $_.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork }
        foreach ($hostAddress in $hostAddresses) {
            if ($hostAddress -ne [System.Net.IPAddress]::Loopback) {
                $subjectAlternativeNames.AddIpAddress($hostAddress)
            }
        }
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
        [Parameter(Mandatory = $true)] [string] $UdpSecret,
        [Parameter(Mandatory = $true)] [string] $AESKey
    )

    $settings = [ordered]@{
        SocketCommand = [ordered]@{
            TlsEnabled = $true
            TlsCertificatePath = 'certificates/peer.pfx'
            TlsCertificatePassword = $Password
            UdpSecret = $UdpSecret
            AESKey = $AESKey
        }
    }

    $localSettingsPath = Join-Path $ProjectPath 'appsettings.Local.json'
    $json = ConvertTo-Json -InputObject $settings -Depth 5
    Set-Content -LiteralPath $localSettingsPath -Value $json -Encoding utf8
}

$console1Path = Join-Path $PSScriptRoot 'SocketCommand.Console'
$console2Path = Join-Path $PSScriptRoot 'SocketCommand.Console2'
if ($TrustGeneratedCertificates) {
    Remove-PreviousExampleTrust -ProjectPath $console1Path
    Remove-PreviousExampleTrust -ProjectPath $console2Path
}

$console1Identity = New-ExampleIdentity -ProjectPath $console1Path
$console2Identity = New-ExampleIdentity -ProjectPath $console2Path
$udpSecret = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$aesKey = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))

Write-LocalTlsSettings -ProjectPath $console1Path -Password $console1Identity.Password -UdpSecret $udpSecret -AESKey $aesKey
Write-LocalTlsSettings -ProjectPath $console2Path -Password $console2Identity.Password -UdpSecret $udpSecret -AESKey $aesKey

if ($TrustGeneratedCertificates) {
    Add-ExampleCertificateToCurrentUserTrust -Identity $console1Identity
    Add-ExampleCertificateToCurrentUserTrust -Identity $console2Identity
}

Write-Host 'Generated separate self-signed peer certificates and local TLS settings.'
Write-Host 'The PFX files and appsettings.Local.json are ignored by Git.'
if ($TrustGeneratedCertificates) {
    Write-Host 'Added both certificates to the CurrentUser Root trust store.'
}
else {
    Write-Host 'Run again with -TrustGeneratedCertificates to trust them in the CurrentUser Root store.'
}
Write-Host 'Build and run both console examples after generating these files.'
