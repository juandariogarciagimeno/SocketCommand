namespace SocketCommand.UnitTest;

using SocketCommand.Hosting.Core;
using System.IO;

[TestFixture]
public class SocketMessageHeaderTest
{
    [Test]
    public void Encode_and_parse_round_trip_command_correlation_id_and_body()
    {
        var correlationId = Guid.NewGuid();
        var header = SocketMessageHeader.Encode("1234567890ABCDEF", correlationId);
        var message = header.Concat(new byte[] { 1, 2, 3 }).ToArray();

        var parsed = SocketMessageHeader.Parse(message);

        Assert.That(parsed.Command, Is.EqualTo("1234567890ABCDEF"));
        Assert.That(parsed.CorrelationId, Is.EqualTo(correlationId));
        Assert.That(parsed.Body, Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(parsed.IsInternal, Is.False);
        Assert.That(parsed.IsResponse, Is.False);
    }

    [Test]
    public void Encode_writes_correlation_id_in_canonical_network_byte_order()
    {
        var correlationId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

        var header = SocketMessageHeader.Encode("ping", correlationId);

        Assert.That(header.AsSpan(SocketMessageHeader.CommandOffset + 16, 16).ToArray(),
            Is.EqualTo(Convert.FromHexString("00112233445566778899AABBCCDDEEFF")));
        Assert.That(SocketMessageHeader.Parse(header).CorrelationId, Is.EqualTo(correlationId));
    }

    [Test]
    public void Encode_and_parse_round_trip_response_flag()
    {
        var header = SocketMessageHeader.Encode("reply", Guid.NewGuid(), isResponse: true);

        var parsed = SocketMessageHeader.Parse(header);

        Assert.That(parsed.IsResponse, Is.True);
        Assert.That(parsed.IsInternal, Is.False);
    }

    [TestCase("")]
    [TestCase("1234567890ABCDEFG")]
    [TestCase("non-ascii-ñ")]
    [TestCase("bad\nname")]
    public void Encode_rejects_invalid_command_names(string command)
    {
        Assert.Throws<ArgumentException>(() => SocketMessageHeader.Encode(command, Guid.NewGuid()));
    }

    [Test]
    public void Parse_rejects_truncated_headers()
    {
        Assert.Throws<InvalidDataException>(() => SocketMessageHeader.Parse(new byte[SocketMessageHeader.Length - 1]));
    }

    [Test]
    public void Parse_rejects_empty_command_name()
    {
        var header = new byte[SocketMessageHeader.Length];
        header[0] = (byte)'S';
        header[1] = (byte)'C';
        header[SocketMessageHeader.VersionOffset] = SocketMessageHeader.CurrentVersion;
        header[SocketMessageHeader.CommandTypeOffset] = 0x02;

        Assert.Throws<InvalidDataException>(() => SocketMessageHeader.Parse(header));
    }

    [Test]
    public void Parse_rejects_unknown_command_type()
    {
        var header = SocketMessageHeader.Encode("ping", Guid.NewGuid());
        header[SocketMessageHeader.CommandTypeOffset] = 0x00;

        Assert.Throws<InvalidDataException>(() => SocketMessageHeader.Parse(header));
    }

    [Test]
    public void Parse_rejects_unsupported_protocol_version()
    {
        var header = SocketMessageHeader.Encode("ping", Guid.NewGuid());
        header[SocketMessageHeader.VersionOffset] = SocketMessageHeader.CurrentVersion + 1;

        var error = Assert.Throws<InvalidDataException>(() => SocketMessageHeader.Parse(header));

        Assert.That(error!.Message, Does.Contain("version"));
    }

    [Test]
    public void Parse_rejects_an_unversioned_legacy_header()
    {
        var header = SocketMessageHeader.Encode("ping", Guid.NewGuid());
        header[0] = (byte)'p';

        var error = Assert.Throws<InvalidDataException>(() => SocketMessageHeader.Parse(header));

        Assert.That(error!.Message, Does.Contain("marker"));
    }

    [Test]
    public void Parse_rejects_nonzero_data_after_command_terminator()
    {
        var header = SocketMessageHeader.Encode("ping", Guid.NewGuid());
        header[SocketMessageHeader.CommandOffset + 5] = 1;

        Assert.Throws<InvalidDataException>(() => SocketMessageHeader.Parse(header));
    }
}
