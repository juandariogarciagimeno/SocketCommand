// --------------------------------------------------------------------------------------------------
// <copyright file="SocketMessageHeader.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using System.IO;
using System.Text;

/// <summary>
/// Encodes and validates the fixed-size command header.
/// </summary>
internal static class SocketMessageHeader
{
    internal const int VersionOffset = 2;
    internal const int CommandOffset = 3;
    private const int CommandLength = 16;
    private const byte InternalCommand = 0x01;
    private const byte UserCommand = 0x02;
    private const byte ResponseCommand = 0x03;
    internal const int CommandTypeOffset = CommandOffset + CommandLength + 16;
    internal const int Length = CommandTypeOffset + 1;
    internal const byte CurrentVersion = 2;

    internal static byte[] Encode(string command, Guid correlationId, bool isInternal = false, bool isResponse = false)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Length is < 1 or > CommandLength || command.Any(character => character is < ' ' or > '~'))
        {
            throw new ArgumentException($"Command names must contain 1 to {CommandLength} printable ASCII characters.", nameof(command));
        }

        var header = new byte[Length];
        header[0] = (byte)'S';
        header[1] = (byte)'C';
        header[VersionOffset] = CurrentVersion;
        Encoding.ASCII.GetBytes(command).CopyTo(header, CommandOffset);
        correlationId.TryWriteBytes(header.AsSpan(CommandOffset + CommandLength, 16), bigEndian: true, out _);
        header[CommandTypeOffset] = isInternal ? InternalCommand : isResponse ? ResponseCommand : UserCommand;
        return header;
    }

    internal static (string Command, Guid CorrelationId, byte[] Body, bool IsInternal, bool IsResponse) Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < Length)
        {
            throw new InvalidDataException($"Message header must contain at least {Length} bytes.");
        }

        if (data[0] != (byte)'S' || data[1] != (byte)'C')
        {
            throw new InvalidDataException("Invalid socket protocol marker.");
        }

        var version = data[VersionOffset];
        if (version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported socket protocol version: {version}.");
        }

        var commandBytes = data.AsSpan(CommandOffset, CommandLength);
        var firstNull = commandBytes.IndexOf((byte)0);
        var commandLength = firstNull < 0 ? CommandLength : firstNull;
        if (commandLength == 0)
        {
            throw new InvalidDataException("Command name cannot be empty.");
        }

        for (var index = 0; index < commandBytes.Length; index++)
        {
            var value = commandBytes[index];
            if (index >= commandLength)
            {
                if (value != 0)
                {
                    throw new InvalidDataException("Command header contains data after its null terminator.");
                }
            }
            else if (value < 0x20 || value > 0x7E)
            {
                throw new InvalidDataException("Command name must contain printable ASCII characters only.");
            }
        }

        var commandType = data[CommandTypeOffset];
        if (commandType is not(InternalCommand or UserCommand or ResponseCommand))
        {
            throw new InvalidDataException($"Unknown command type: {commandType}.");
        }

        return (
            Encoding.ASCII.GetString(commandBytes[..commandLength]),
            new Guid(data.AsSpan(CommandOffset + CommandLength, 16), bigEndian: true),
            data.AsSpan(Length).ToArray(),
            commandType == InternalCommand,
            commandType == ResponseCommand);
    }
}
