// --------------------------------------------------------------------------------------------------
// <copyright file="DefaultSocketMessageAESEncryption.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Defaults;

using Microsoft.Extensions.Options;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;
using System.Security.Cryptography;

/// <summary>
/// Encrypts socket messages with AES-GCM and a fresh nonce for each message.
/// </summary>
public sealed class DefaultSocketMessageAESEncryption : ISocketMessageEncryption
{
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private readonly byte[] key;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultSocketMessageAESEncryption"/> class.
    /// </summary>
    /// <param name="config">Socket configuration containing the AES key.</param>
    public DefaultSocketMessageAESEncryption(IOptions<SocketConfiguration> config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var encodedKey = config.Value?.AESKey;
        if (string.IsNullOrWhiteSpace(encodedKey))
        {
            throw new InvalidOperationException($"{nameof(SocketConfiguration.AESKey)} must be configured when AES-GCM encryption is enabled.");
        }

        try
        {
            key = Convert.FromBase64String(encodedKey);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"{nameof(SocketConfiguration.AESKey)} must be a valid Base64 string.", nameof(config), ex);
        }

        if (key.Length is not(16 or 24 or 32))
        {
            throw new ArgumentException($"{nameof(SocketConfiguration.AESKey)} must decode to 16, 24, or 32 bytes.", nameof(config));
        }
    }

    /// <inheritdoc />
    public Task<byte[]> Encrypt(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var ciphertext = new byte[data.Length];
        var tag = new byte[TagLength];
        using var aes = new AesGcm(key, TagLength);
        aes.Encrypt(nonce, data, ciphertext, tag);

        var result = new byte[NonceLength + TagLength + ciphertext.Length];
        nonce.CopyTo(result, 0);
        tag.CopyTo(result, NonceLength);
        ciphertext.CopyTo(result, NonceLength + TagLength);
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<byte[]> Decrypt(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < NonceLength + TagLength)
        {
            throw new CryptographicException("The encrypted message is shorter than its nonce and authentication tag.");
        }

        var nonce = data.AsSpan(0, NonceLength);
        var tag = data.AsSpan(NonceLength, TagLength);
        var ciphertext = data.AsSpan(NonceLength + TagLength);
        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagLength);
        aes.Decrypt(nonce, ciphertext, tag, plaintext);
        return Task.FromResult(plaintext);
    }
}
