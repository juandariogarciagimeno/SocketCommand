// --------------------------------------------------------------------------------------------------
// <copyright file="SocketConfigurationValidator.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Config;

using Microsoft.Extensions.Options;
using SocketCommand.Hosting.Core;

/// <summary>
/// Validates socket configuration values before the host starts.
/// </summary>
internal sealed class SocketConfigurationValidator : IValidateOptions<SocketConfiguration>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, SocketConfiguration options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        ValidatePort(options.Port, nameof(options.Port), failures);
        ValidatePort(options.UdpPort, nameof(options.UdpPort), failures);

        if (options.BufferSize <= 0)
        {
            failures.Add($"{nameof(options.BufferSize)} must be greater than zero.");
        }

        if (options.MaxMessageSize < SocketMessageHeader.Length)
        {
            failures.Add($"{nameof(options.MaxMessageSize)} must be at least {SocketMessageHeader.Length} bytes to fit a message header.");
        }

        if (options.MaxDecompressedMessageSize <= 0)
        {
            failures.Add($"{nameof(options.MaxDecompressedMessageSize)} must be greater than zero.");
        }

        if (options.Timeout <= 0)
        {
            failures.Add($"{nameof(options.Timeout)} must be greater than zero.");
        }

        if (options.KeepAlivePeriod <= 0)
        {
            failures.Add($"{nameof(options.KeepAlivePeriod)} must be greater than zero.");
        }

        if (options.KeepAliveThreshold <= 0)
        {
            failures.Add($"{nameof(options.KeepAliveThreshold)} must be greater than zero.");
        }

        if (options.UdpDiscoveryEnabled && string.IsNullOrWhiteSpace(options.UdpSecret))
        {
            failures.Add($"{nameof(options.UdpSecret)} is required when UDP discovery is enabled.");
        }

        ValidateEncryption(options, failures);
        ValidateTls(options, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidatePort(int port, string propertyName, ICollection<string> failures)
    {
        if (port is < 0 or > 65535)
        {
            failures.Add($"{propertyName} must be between 0 and 65535.");
        }
    }

    private static void ValidateEncryption(SocketConfiguration options, ICollection<string> failures)
    {
        var hasKey = !string.IsNullOrWhiteSpace(options.AESKey);
        var hasIv = !string.IsNullOrWhiteSpace(options.AESIV);
        if (!hasKey)
        {
            if (options.AesEncryptionEnabled)
            {
                failures.Add($"{nameof(options.AESKey)} is required when AES-GCM encryption is enabled.");
            }

            if (hasIv)
            {
                failures.Add($"{nameof(options.AESKey)} is required when the legacy {nameof(options.AESIV)} setting is supplied.");
            }

            return;
        }

        try
        {
            var key = Convert.FromBase64String(options.AESKey!);
            if (key.Length is not(16 or 24 or 32))
            {
                failures.Add($"{nameof(options.AESKey)} must decode to 16, 24, or 32 bytes.");
            }
        }
        catch (FormatException)
        {
            failures.Add($"{nameof(options.AESKey)} must be a valid Base64 string.");
        }
    }

    private static void ValidateTls(SocketConfiguration options, ICollection<string> failures)
    {
        if (!options.TlsEnabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(options.TlsCertificatePath))
        {
            failures.Add($"{nameof(options.TlsCertificatePath)} is required when TLS is enabled.");
        }
        else if (!File.Exists(TlsCertificatePathResolver.Resolve(options.TlsCertificatePath)))
        {
            failures.Add($"{nameof(options.TlsCertificatePath)} must point to an existing certificate bundle.");
        }
    }
}
