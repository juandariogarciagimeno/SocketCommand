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
    internal const int Length = 33;
    private const int CommandLength = 16;
    private const byte InternalCommand = 0x01;
    private const byte UserCommand = 0x02;
    private const byte ResponseCommand = 0x03;

    internal static byte[] Encode(string command, Guid correlationId, bool isInternal = false, bool isResponse = false)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Length is < 1 or > CommandLength || command.Any(character => character is < ' ' or > '~'))
        {
            throw new ArgumentException($"Command names must contain 1 to {CommandLength} printable ASCII characters.", nameof(command));
        }

        var header = new byte[Length];
        Encoding.ASCII.GetBytes(command).CopyTo(header, 0);
        correlationId.ToByteArray().CopyTo(header, CommandLength);
        header[Length - 1] = isInternal ? InternalCommand : isResponse ? ResponseCommand : UserCommand;
        return header;
    }

    internal static (string Command, Guid CorrelationId, byte[] Body, bool IsInternal, bool IsResponse) Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < Length)
        {
            throw new InvalidDataException($"Message header must contain at least {Length} bytes.");
        }

        var commandBytes = data.AsSpan(0, CommandLength);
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

        var commandType = data[Length - 1];
        if (commandType is not(InternalCommand or UserCommand or ResponseCommand))
        {
            throw new InvalidDataException($"Unknown command type: {commandType}.");
        }

        return (
            Encoding.ASCII.GetString(commandBytes[..commandLength]),
            new Guid(data.AsSpan(CommandLength, 16)),
            data.AsSpan(Length).ToArray(),
            commandType == InternalCommand,
            commandType == ResponseCommand);
    }
}
