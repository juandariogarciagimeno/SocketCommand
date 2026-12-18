// --------------------------------------------------------------------------------------------------
// <copyright file="ILimitedSocketMessageCompressor.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Abstractions.Interfaces;

/// <summary>
/// A compressor that can enforce an output limit while decompressing.
/// </summary>
public interface ILimitedSocketMessageCompressor : ISocketMessageCompressor
{
    /// <summary>
    /// Decompresses data while limiting the size of the result.
    /// </summary>
    /// <param name="data">Compressed data.</param>
    /// <param name="maxOutputSize">Maximum decompressed size in bytes.</param>
    /// <returns>Decompressed data.</returns>
    byte[] Decompress(byte[] data, int maxOutputSize);
}
