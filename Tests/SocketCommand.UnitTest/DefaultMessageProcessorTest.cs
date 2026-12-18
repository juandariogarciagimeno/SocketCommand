namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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

    [Test]
    public void DecryptAndDecompress_passes_limit_to_limited_compressor()
    {
        var serializer = new Mock<ISocketMessageSerializer>();
        var compressor = new Mock<ILimitedSocketMessageCompressor>();
        compressor.Setup(provider => provider.Decompress(It.IsAny<byte[]>(), 128)).Returns([1, 2, 3]);
        using var provider = CreateProvider(serializer.Object, compressor.Object, maxDecompressedSize: 128);
        var processor = new DefaultMessageProcessor(provider);

        var result = processor.DecryptAndDecompress([9]).GetAwaiter().GetResult();

        Assert.That(result, Is.EqualTo(new byte[] { 1, 2, 3 }));
        compressor.Verify(provider => provider.Decompress(It.IsAny<byte[]>(), 128), Times.Once);
    }

    [Test]
    public void DecryptAndDecompress_rejects_oversized_legacy_compressor_output()
    {
        var serializer = new Mock<ISocketMessageSerializer>();
        var compressor = new Mock<ISocketMessageCompressor>();
        compressor.Setup(provider => provider.Decompress(It.IsAny<byte[]>())).Returns(new byte[129]);
        using var provider = CreateProvider(serializer.Object, compressor.Object, maxDecompressedSize: 128);
        var processor = new DefaultMessageProcessor(provider);

        Assert.ThrowsAsync<InvalidDataException>(async () => await processor.DecryptAndDecompress([1]));
    }

    private static ServiceProvider CreateProvider(
        ISocketMessageSerializer serializer,
        ISocketMessageCompressor? compressor = null,
        ISocketMessageEncryption? encryptor = null,
        int? maxDecompressedSize = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(serializer);
        if (maxDecompressedSize.HasValue)
        {
            services.Configure<SocketCommand.Hosting.Config.SocketConfiguration>(options => options.MaxDecompressedMessageSize = maxDecompressedSize.Value);
        }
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
