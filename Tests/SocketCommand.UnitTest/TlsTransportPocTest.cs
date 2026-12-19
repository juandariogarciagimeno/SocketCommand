namespace SocketCommand.UnitTest;

using SocketCommand.Hosting.Core;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

/// <summary>
/// Tests rejection paths for the operating system's TLS certificate policy.
/// </summary>
[TestFixture]
public class TlsTransportPocTest
{
    [Test]
    public void Certificate_callback_rejects_missing_peer_certificate()
    {
        Assert.That(TlsPeerCertificateValidator.IsTrusted(null, SslPolicyErrors.None), Is.False);
    }

    [TestCase(SslPolicyErrors.RemoteCertificateChainErrors, false)]
    [TestCase(SslPolicyErrors.RemoteCertificateNameMismatch, false)]
    [TestCase(SslPolicyErrors.RemoteCertificateNotAvailable, false)]
    public void Certificate_callback_rejects_operating_system_tls_policy_errors(SslPolicyErrors policyErrors, bool expected)
    {
        using var certificate = CreateServerCertificate();

        Assert.That(TlsPeerCertificateValidator.IsTrusted(certificate, policyErrors), Is.EqualTo(expected));
    }

    private static X509Certificate2 CreateServerCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
        subjectAlternativeNames.AddDnsName("localhost");
        request.CertificateExtensions.Add(subjectAlternativeNames.Build());
        using var generatedCertificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var certificateBundle = generatedCertificate.Export(X509ContentType.Pfx, password);
        try
        {
            // Schannel needs a persisted key handle for server authentication on Windows.
            return new X509Certificate2(certificateBundle, password, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(certificateBundle);
        }
    }

}
