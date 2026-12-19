namespace SocketCommand.UnitTest;

using Microsoft.Extensions.Options;
using SocketCommand.Hosting.Config;

[TestFixture]
public class SocketConfigurationValidatorTest
{
    private readonly SocketConfigurationValidator validator = new();

    [Test]
    public void Validate_accepts_default_configuration()
    {
        var result = validator.Validate(Options.DefaultName, new SocketConfiguration());

        Assert.That(result.Succeeded, Is.True);
    }

    [Test]
    public void Validate_requires_a_udp_secret_when_discovery_is_enabled()
    {
        var options = new SocketConfiguration { UdpDiscoveryEnabled = true };

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains(nameof(options.UdpSecret)));
    }

    [TestCase("Port", -1)]
    [TestCase("Port", 65536)]
    [TestCase("UdpPort", -1)]
    [TestCase("UdpPort", 65536)]
    [TestCase("BufferSize", 0)]
    [TestCase("MaxMessageSize", 35)]
    [TestCase("MaxDecompressedMessageSize", 0)]
    [TestCase("Timeout", 0)]
    [TestCase("KeepAlivePeriod", 0)]
    [TestCase("KeepAliveThreshold", 0)]
    public void Validate_rejects_out_of_range_integer_settings(string setting, int value)
    {
        var options = new SocketConfiguration();
        switch (setting)
        {
            case "Port":
                options.Port = value;
                break;
            case "UdpPort":
                options.UdpPort = value;
                break;
            case "BufferSize":
                options.BufferSize = value;
                break;
            case "MaxMessageSize":
                options.MaxMessageSize = value;
                break;
            case "MaxDecompressedMessageSize":
                options.MaxDecompressedMessageSize = value;
                break;
            case "Timeout":
                options.Timeout = value;
                break;
            case "KeepAlivePeriod":
                options.KeepAlivePeriod = value;
                break;
            case "KeepAliveThreshold":
                options.KeepAliveThreshold = value;
                break;
        }

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains(setting));
    }

    [Test]
    public void Validate_requires_a_key_when_legacy_iv_is_supplied()
    {
        var options = new SocketConfiguration { AESIV = Convert.ToBase64String(new byte[16]) };

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains(nameof(options.AESKey)));
    }

    [Test]
    public void Validate_requires_an_aes_key_when_builtin_encryption_is_enabled()
    {
        var options = new SocketConfiguration { AesEncryptionEnabled = true };

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains(nameof(options.AESKey)));
    }

    [Test]
    public void Validate_rejects_invalid_base64_encryption_material()
    {
        var options = new SocketConfiguration { AESKey = "bad-key" };

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains("Base64"));
    }

    [Test]
    public void Validate_rejects_wrong_aes_key_size()
    {
        var options = new SocketConfiguration
        {
            AESKey = Convert.ToBase64String([1]),
        };

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains(nameof(options.AESKey)));
    }

    [Test]
    public void Validate_ignores_legacy_iv_when_key_is_valid()
    {
        var options = new SocketConfiguration
        {
            AESKey = Convert.ToBase64String(new byte[32]),
            AESIV = Convert.ToBase64String(new byte[12]),
        };

        var result = validator.Validate(Options.DefaultName, options);

        Assert.That(result.Succeeded, Is.True);
    }

    [Test]
    public void Validate_requires_a_local_certificate_when_tls_is_enabled()
    {
        var result = validator.Validate(Options.DefaultName, new SocketConfiguration { TlsEnabled = true });

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures, Has.Some.Contains(nameof(SocketConfiguration.TlsCertificatePath)));
    }

    [Test]
    public void Validate_accepts_tls_certificate_path_without_custom_peer_pins()
    {
        var certificatePath = Path.GetTempFileName();
        try
        {
            var options = new SocketConfiguration { TlsEnabled = true, TlsCertificatePath = certificatePath };

            var result = validator.Validate(Options.DefaultName, options);

            Assert.That(result.Succeeded, Is.True);
        }
        finally
        {
            File.Delete(certificatePath);
        }
    }
}
