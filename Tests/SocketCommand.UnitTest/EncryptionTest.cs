using Microsoft.Extensions.Options;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Defaults;
using System.Security.Cryptography;
using System.Text;

namespace SocketCommand.UnitTest;

[TestFixture]
public class EncryptionTest
{
    private static readonly string ValidKey = Convert.ToBase64String(Enumerable.Range(0, 32).Select(value => (byte)value).ToArray());

    [Test]
    public async Task Encrypt_and_decrypt_round_trip()
    {
        var encryptor = CreateEncryptor(ValidKey);
        var plaintext = Encoding.UTF8.GetBytes("SocketCommand authenticated message");

        var encrypted = await encryptor.Encrypt(plaintext);
        var decrypted = await encryptor.Decrypt(encrypted);

        Assert.That(decrypted, Is.EqualTo(plaintext));
        Assert.That(encrypted.Length, Is.EqualTo(12 + 16 + plaintext.Length));
    }

    [Test]
    public async Task Encrypt_uses_a_different_nonce_for_each_message()
    {
        var encryptor = CreateEncryptor(ValidKey);
        var plaintext = Encoding.UTF8.GetBytes("same message");

        var first = await encryptor.Encrypt(plaintext);
        var second = await encryptor.Encrypt(plaintext);

        Assert.That(first.AsSpan(0, 12).ToArray(), Is.Not.EqualTo(second.AsSpan(0, 12).ToArray()));
        Assert.That(first, Is.Not.EqualTo(second));
    }

    [Test]
    public async Task Decrypt_rejects_modified_ciphertext_or_tag()
    {
        var encryptor = CreateEncryptor(ValidKey);
        var encrypted = await encryptor.Encrypt(Encoding.UTF8.GetBytes("authenticated"));
        encrypted[^1] ^= 0x01;

        Assert.CatchAsync<CryptographicException>(async () => await encryptor.Decrypt(encrypted));
    }

    [Test]
    public void Decrypt_rejects_truncated_payload()
    {
        var encryptor = CreateEncryptor(ValidKey);

        Assert.ThrowsAsync<CryptographicException>(async () => await encryptor.Decrypt(new byte[27]));
    }

    [Test]
    public void Constructor_requires_an_explicit_key()
    {
        var options = Options.Create(new SocketConfiguration());

        Assert.Throws<InvalidOperationException>(() => new DefaultSocketMessageAESEncryption(options));
    }

    [TestCase("bad-key")]
    [TestCase("AQ==")]
    public void Constructor_rejects_invalid_key_encoding_or_size(string key)
    {
        var options = Options.Create(new SocketConfiguration { AESKey = key });

        Assert.Throws<ArgumentException>(() => new DefaultSocketMessageAESEncryption(options));
    }

    private static DefaultSocketMessageAESEncryption CreateEncryptor(string key)
    {
        return new DefaultSocketMessageAESEncryption(Options.Create(new SocketConfiguration { AESKey = key }));
    }
}
