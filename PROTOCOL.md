# SocketCommand wire protocol v2

This document is normative for peers that implement the SocketCommand TCP or UDP protocols. NuGet package version and wire protocol version are separate version numbers; the 2.0.0 packages use TCP protocol version 2.

## TCP transport and frame

A TCP connection carries frames in both directions. Each frame is:

| Offset | Size | Encoding | Meaning |
|---:|---:|---|---|
| 0 | 4 | signed 32-bit big-endian; valid range 1..`MaxMessageSize` | Payload length in bytes, excluding this prefix |
| 4 | length | bytes | Encoded message payload |

A frame payload is the 36-byte header followed by the body after the configured body transforms. `MaxMessageSize` applies to the complete encoded frame payload, excluding the 4-byte length prefix. A partial prefix or payload is a truncated frame and terminates the connection. A clean EOF between frames closes the connection normally.

## Header

| Payload offset | Size | Encoding | Meaning |
|---:|---:|---|---|
| 0 | 2 | ASCII | Marker bytes `SC` |
| 2 | 1 | unsigned byte | Protocol version, exactly `2` |
| 3 | 16 | ASCII, zero padded | Command name (1..16 printable ASCII bytes) |
| 19 | 16 | RFC 4122 / canonical UUID byte order | Correlation ID |
| 35 | 1 | unsigned byte | Message kind: `0x01` internal, `0x02` command request, `0x03` response |
| 36 | remaining | bytes | Encoded body; may be empty for bodyless commands |

A command must not contain NUL or non-printable/non-ASCII characters. If shorter than 16 bytes, it is followed by zero bytes. Any non-zero byte after the first zero terminator is invalid. A full 16-byte command has no terminator.

Correlation IDs are 16 bytes in canonical textual UUID order: UUID `00112233-4455-6677-8899-aabbccddeeff` is transmitted as hex `00112233445566778899aabbccddeeff`. A request's response uses the same ID and message kind `0x03`. Internal messages use kind `0x01`. Peers should treat IDs as opaque identifiers and match responses to outstanding requests.

Example header for command `ping`, zero correlation ID, request kind: `53 43 02 70 69 6e 67 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 02`.

## Body transformation

The body serializer is selected by the application. The built-in serializer supports decorated message types and property ordering via `SocketMessageAttribute` and `OrderAttribute`. Both peers need compatible serializers and matching custom transport options.

The configured outbound transform order is:

1. Serialize application data (for command payloads).
2. Prepend the 36-byte header to the serialized bytes.
3. Compress the combined header and body, if a compressor is registered.
4. Encrypt the compressed bytes, if an encryptor is registered.
5. Add the 4-byte frame prefix.

Receive processing reverses the transforms: decrypt, decompress, parse the header, then deserialize the body. Empty-body commands still carry the 36-byte header before compression/encryption. The built-in AES provider uses AES-GCM and encodes the encrypted payload as `nonce (12 bytes) || authentication tag (16 bytes) || ciphertext`. AES keys must be shared between peers. Compression and message-level encryption are optional bilateral settings; protocol v2 has no feature-negotiation handshake.

TLS protects the entire TCP byte stream when enabled, independently of message transforms. Each peer can accept inbound and create outbound connections. Every TLS-enabled peer presents its configured certificate; certificate chain and name checks follow the operating system trust policy. A TLS-enabled connection does not downgrade to plaintext.

## UDP discovery

With `WithUdpDiscovery()` enabled, a peer listens on configured `UdpPort` and answers matching discovery requests. Requests must carry the configured shared `UdpSecret`; invalid or missing secrets receive no answer. The response advertises the TCP port. `Discover(port, timeout)` collects results until its timeout (defaults to the configured UDP port and library timeout behavior). Discovery is not transport encryption or authentication for TCP; use TLS and appropriate trust configuration for that.

## Compatibility and migration

Protocol v2 is incompatible with the earlier unversioned header and protocol v1. The receiver rejects a missing `SC` marker or any version other than 2. Upgrade all communicating peers together. There is no automatic negotiation or dual-version fallback. The UUID byte order in v2 is canonical network order; implementations must not use .NET's legacy mixed-endian `Guid.ToByteArray()` representation.
