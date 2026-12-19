// --------------------------------------------------------------------------------------------------
// <copyright file="SocketConfigurationValidator.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Config;

using Microsoft.Extensions.Options;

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

        if (options.MaxMessageSize < 33)
        {
            failures.Add($"{nameof(options.MaxMessageSize)} must be at least 33 bytes to fit a message header.");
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

        var trustedThumbprints = options.TrustedPeerCertificateThumbprints;
        if (trustedThumbprints is null || trustedThumbprints.Length == 0)
        {
            failures.Add($"At least one {nameof(options.TrustedPeerCertificateThumbprints)} entry is required when TLS is enabled.");
        }
        else
        {
            foreach (var thumbprint in trustedThumbprints)
            {
                if (string.IsNullOrWhiteSpace(thumbprint))
                {
                    failures.Add($"Each {nameof(options.TrustedPeerCertificateThumbprints)} value must be a SHA-256 thumbprint in hexadecimal.");
                    break;
                }

                var normalized = thumbprint.Replace(":", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
                if (normalized.Length != 64 || normalized.Any(character => !Uri.IsHexDigit(character)))
                {
                    failures.Add($"Each {nameof(options.TrustedPeerCertificateThumbprints)} value must be a SHA-256 thumbprint in hexadecimal.");
                    break;
                }
            }
        }
    }
}
