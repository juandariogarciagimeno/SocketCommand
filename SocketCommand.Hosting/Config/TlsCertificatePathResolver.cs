// --------------------------------------------------------------------------------------------------
// <copyright file="TlsCertificatePathResolver.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Config;

/// <summary>
/// Resolves configured certificate paths relative to the application base directory.
/// </summary>
internal static class TlsCertificatePathResolver
{
    internal static string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
    }
}
