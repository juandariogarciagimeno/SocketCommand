// --------------------------------------------------------------------------------------------------
// <copyright file="MessageFrameProtocol.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using System.Buffers.Binary;
using System.IO;

/// <summary>
/// Reads and writes length-prefixed TCP message frames.
/// </summary>
internal static class MessageFrameProtocol
{
    private const int PrefixLength = sizeof(int);

    /// <summary>
    /// Reads one frame. Returns null when the stream ends before a new frame begins.
    /// </summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="maxMessageSize">Maximum permitted payload length.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The payload, or null at clean end of stream.</returns>
    internal static async Task<byte[]?> ReadAsync(Stream stream, int maxMessageSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageSize);

        var prefix = new byte[PrefixLength];
        if (!await ReadExactlyAsync(stream, prefix, allowCleanEof: true, cancellationToken))
        {
            return null;
        }

        var frameLength = BinaryPrimitives.ReadInt32BigEndian(prefix);
        if (frameLength < 1 || frameLength > maxMessageSize)
        {
            throw new InvalidDataException($"Invalid message frame length: {frameLength}.");
        }

        var payload = new byte[frameLength];
        await ReadExactlyAsync(stream, payload, allowCleanEof: false, cancellationToken);
        return payload;
    }

    /// <summary>
    /// Writes one frame while preventing concurrent writes from interleaving.
    /// </summary>
    /// <param name="stream">The output stream.</param>
    /// <param name="payload">The frame payload.</param>
    /// <param name="maxMessageSize">Maximum permitted payload length.</param>
    /// <param name="writeSemaphore">Per-connection write gate.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the write.</returns>
    internal static async Task WriteAsync(
        Stream stream,
        ReadOnlyMemory<byte> payload,
        int maxMessageSize,
        SemaphoreSlim writeSemaphore,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(writeSemaphore);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageSize);

        if (payload.Length < 1 || payload.Length > maxMessageSize)
        {
            throw new InvalidDataException($"Encoded message size must be between 1 and {maxMessageSize} bytes.");
        }

        var frame = new byte[PrefixLength + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, PrefixLength), payload.Length);
        payload.Span.CopyTo(frame.AsSpan(PrefixLength));

        await writeSemaphore.WaitAsync(cancellationToken);
        try
        {
            await stream.WriteAsync(frame, cancellationToken);
        }
        finally
        {
            writeSemaphore.Release();
        }
    }

    private static async Task<bool> ReadExactlyAsync(Stream stream, Memory<byte> buffer, bool allowCleanEof, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], cancellationToken);
            if (read == 0)
            {
                if (allowCleanEof && offset == 0)
                {
                    return false;
                }

                throw new EndOfStreamException("The peer closed the connection in the middle of a message frame.");
            }

            offset += read;
        }

        return true;
    }
}
