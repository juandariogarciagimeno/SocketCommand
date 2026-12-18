// --------------------------------------------------------------------------------------------------
// <copyright file="DiscoveryProtocol.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using SocketCommand.Hosting.Models;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Validates UDP discovery requests and creates their responses.
/// </summary>
internal static class DiscoveryProtocol
{
    internal static DiscoveryResponse? CreateResponse(DiscoveryRequest? request, string? expectedSecret, int tcpPort)
    {
        if (request is null || string.IsNullOrEmpty(request.SecretKey) || string.IsNullOrEmpty(expectedSecret))
        {
            return null;
        }

        var supplied = Encoding.UTF8.GetBytes(request.SecretKey);
        var expected = Encoding.UTF8.GetBytes(expectedSecret);
        if (!CryptographicOperations.FixedTimeEquals(supplied, expected))
        {
            return null;
        }

        return new DiscoveryResponse { TcpPort = tcpPort };
    }
}
