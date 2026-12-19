// --------------------------------------------------------------------------------------------------
// <copyright file="TlsPeerCertificateValidator.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

/// <summary>
/// Delegates peer certificate trust and hostname validation to the operating system TLS policy.
/// </summary>
internal static class TlsPeerCertificateValidator
{
    internal static bool IsTrusted(X509Certificate? certificate, SslPolicyErrors policyErrors)
    {
        return certificate is not null && policyErrors == SslPolicyErrors.None;
    }
}
