// --------------------------------------------------------------------------------------------------
// <copyright file="SocketConfiguration.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Config;

/// <summary>
/// Config model for Socket data.
/// </summary>
public class SocketConfiguration
{
    /// <summary>
    /// Gets or sets the Port for TCP connection.
    /// </summary>
    public int Port { get; set; } = 0;

    /// <summary>
    /// Gets or sets the Port for UDP connection.
    /// </summary>
    public int UdpPort { get; set; } = 5052;

    /// <summary>
    /// Gets or sets the timeout (in miliseconds) for synchronous TCP messages. Default value is 5 secondds.
    /// </summary>
    public int Timeout { get; set; } = 5000;

    /// <summary>
    /// Gets or sets the period (in miliseconds) to send keep alive messages. Default value is 30 seconds.
    /// </summary>
    public int KeepAlivePeriod { get; set; } = 30000;

    /// <summary>
    /// Gets or sets the threshold (in number of messages) to send a keep alive message. Default value is 10 messages.
    /// </summary>
    public int KeepAliveThreshold { get; set; } = 10;

    /// <summary>
    /// Gets or sets the secret key for UDP connection.
    /// </summary>
    public string? UdpSecret { get; set; }

    /// <summary>
    /// Gets or sets the BufferSize for TCP Messages.
    /// </summary>
    public int BufferSize { get; set; } = 1024;

    /// <summary>
    /// Gets or sets the maximum size, in bytes, of an encoded TCP message frame.
    /// </summary>
    public int MaxMessageSize { get; set; } = 4 * 1024 * 1024;

    /// <summary>
    /// Gets or sets the maximum size, in bytes, of a decompressed message.
    /// </summary>
    public int MaxDecompressedMessageSize { get; set; } = 16 * 1024 * 1024;

    /// <summary>
    /// Gets or sets the AESKey to use for encryption.
    /// </summary>
    public string? AESKey { get; set; }

    /// <summary>
    /// Gets or sets the legacy AESIV setting. AES-GCM uses a fresh nonce per message and ignores this value.
    /// </summary>
    public string? AESIV { get; set; }

    /// <summary>
    /// Gets or sets whether TLS is required for every TCP connection.
    /// </summary>
    public bool TlsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the path to this peer's PKCS#12 certificate bundle.
    /// </summary>
    public string? TlsCertificatePath { get; set; }

    /// <summary>
    /// Gets or sets the password for the local PKCS#12 certificate bundle.
    /// Supply this through a secret provider rather than a checked-in settings file.
    /// </summary>
    public string? TlsCertificatePassword { get; set; }

    /// <summary>
    /// Gets or sets whether UDP discovery is enabled by the host builder.
    /// </summary>
    internal bool UdpDiscoveryEnabled { get; set; }

    /// <summary>
    /// Gets or sets whether the built-in AES-GCM provider is enabled by the host builder.
    /// </summary>
    internal bool AesEncryptionEnabled { get; set; }
}
