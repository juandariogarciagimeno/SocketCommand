namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Moq;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Defaults;
using System.Security.Cryptography;

[TestFixture]
public class DefaultMessageProcessorTest
{
    [Test]
    public void CompressAndEncrypt_propagates_compressor_errors()
    {
        var serializer = new Mock<ISocketMessageSerializer>();
        var compressor = new Mock<ISocketMessageCompressor>();
        compressor.Setup(provider => provider.Compress(It.IsAny<byte[]>())).Throws(new InvalidDataException("compress failed"));
        using var provider = CreateProvider(serializer.Object, compressor.Object);
        var processor = new DefaultMessageProcessor(provider);

        Assert.ThrowsAsync<InvalidDataException>(async () => await processor.CompressAndEncrypt([1, 2, 3]));
    }

    [Test]
    public void DecryptAndDecompress_propagates_authentication_errors()
    {
        var serializer = new Mock<ISocketMessageSerializer>();
        var encryptor = new Mock<ISocketMessageEncryption>();
        encryptor.Setup(encryption => encryption.Decrypt(It.IsAny<byte[]>()))
            .ThrowsAsync(new CryptographicException("authentication failed"));
        using var provider = CreateProvider(serializer.Object, encryptor: encryptor.Object);
        var processor = new DefaultMessageProcessor(provider);

        Assert.ThrowsAsync<CryptographicException>(async () => await processor.DecryptAndDecompress([1, 2, 3]));
    }

    [Test]
    public void Serialize_propagates_serializer_errors()
    {
        var serializer = new Mock<ISocketMessageSerializer>();
        serializer.Setup(value => value.Serialize(It.IsAny<object>())).Throws(new InvalidDataException("serialize failed"));
        using var provider = CreateProvider(serializer.Object);
        var processor = new DefaultMessageProcessor(provider);

        Assert.ThrowsAsync<InvalidDataException>(async () => await processor.Serialize(new object()));
    }

    [Test]
    public void Deserialize_propagates_decompression_errors()
    {
        var serializer = new Mock<ISocketMessageSerializer>();
        var compressor = new Mock<ISocketMessageCompressor>();
        compressor.Setup(provider => provider.Decompress(It.IsAny<byte[]>())).Throws(new InvalidDataException("decompress failed"));
        using var provider = CreateProvider(serializer.Object, compressor.Object);
        var processor = new DefaultMessageProcessor(provider);

        Assert.ThrowsAsync<InvalidDataException>(async () => await processor.Deserialize([1, 2, 3], typeof(object)));
    }

    private static ServiceProvider CreateProvider(
        ISocketMessageSerializer serializer,
        ISocketMessageCompressor? compressor = null,
        ISocketMessageEncryption? encryptor = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(serializer);
        if (compressor is not null)
        {
            services.AddSingleton(compressor);
        }

        if (encryptor is not null)
        {
            services.AddSingleton(encryptor);
        }

        return services.BuildServiceProvider();
    }
}
