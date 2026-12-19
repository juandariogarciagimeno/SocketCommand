// --------------------------------------------------------------------------------------------------
// <copyright file="TlsPeerCertificateValidator.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

/// <summary>
/// Validates peer certificates against configured SHA-256 certificate pins.
/// </summary>
internal static class TlsPeerCertificateValidator
{
    internal static bool IsTrusted(X509Certificate? certificate, IEnumerable<string> trustedThumbprints)
    {
        if (certificate is null)
        {
            return false;
        }

        using var peerCertificate = new X509Certificate2(certificate);
        var now = DateTime.UtcNow;
        if (now < peerCertificate.NotBefore.ToUniversalTime() || now > peerCertificate.NotAfter.ToUniversalTime())
        {
            return false;
        }

        var actualThumbprint = peerCertificate.GetCertHash(HashAlgorithmName.SHA256);
        foreach (var trustedThumbprint in trustedThumbprints)
        {
            var normalizedThumbprint = trustedThumbprint.Replace(":", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
            byte[] expectedThumbprint;
            try
            {
                expectedThumbprint = Convert.FromHexString(normalizedThumbprint);
            }
            catch (FormatException)
            {
                continue;
            }

            if (CryptographicOperations.FixedTimeEquals(actualThumbprint, expectedThumbprint))
            {
                return true;
            }
        }

        return false;
    }
}
