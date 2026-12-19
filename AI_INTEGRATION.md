# SocketCommand integration guide for AI coding assistants

Use this guide as the package's integration contract when modifying or generating application code. It targets `SocketCommand.Hosting` 2.0.0 on .NET 10. Refer to `API_REFERENCE.md` for the public API catalogue and `PROTOCOL.md` for the wire format.

## Choose packages

- Add `SocketCommand.Hosting` to each application that runs a socket host or opens connections.
- Add `SocketCommand.Abstractions` to projects defining shared message DTOs or custom serializers, compressors, or encryptors.
- Add `SocketCommand.Compression.7Zip` only when LZMA compression is desired.
- Keep all SocketCommand package versions at `2.0.0`. All peers must use TCP protocol v2; v1/unversioned peers cannot communicate with v2.

## Recommended integration pattern

```csharp
using Microsoft.Extensions.Hosting;
using SocketCommand.Abstractions.Attributes;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting;
using SocketCommand.Compression._7Zip;

var builder = Host.CreateApplicationBuilder(args);
builder.AddSocketCommand()
    .With7ZipCompression() // omit unless required by the peer
    .WithAESEncryption()   // omit unless configured identically on every peer
    .WithCommand("sum", (AddRequest request) =>
        Task.FromResult(new AddResponse { Value = request.Left + request.Right }));
var app = builder.Build();
await app.StartAsync();
var peers = app.Services.GetRequiredService<IConnectionManager>();
var peer = await peers.ConnectTo("127.0.0.1", 5050);
if (peer is not null)
{
    var result = await peer.Send<AddRequest, AddResponse>("sum", new AddRequest { Left = 2, Right = 3 });
}

[SocketMessage]
public sealed class AddRequest
{
    [Order(1)] public int Left { get; set; }
    [Order(2)] public int Right { get; set; }
}

[SocketMessage]
public sealed class AddResponse
{
    [Order(1)] public int Value { get; set; }
}
```

Use the exact same DTO member order and compatible serializer/compression/encryption settings on both peers. The command handler should return the response object for request/response calls. For one-way calls, use `Send(command, data)` and a handler that processes the body. A handler can accept the caller `ISocketManager` to send messages back.

## Configuration checklist

Bind settings under `SocketCommand`:

- Set a stable TCP `Port` when peers connect by address. `0` selects an ephemeral port.
- If using UDP discovery, call `WithUdpDiscovery()` and set identical non-empty `UdpSecret` and `UdpPort` on all peers.
- If using AES, call `WithAESEncryption()` and configure the same Base64 AES key (16, 24, or 32 decoded bytes) on all peers. AES-GCM creates a fresh nonce per message. `AESIV` is obsolete and ignored.
- If using TLS, set `TlsEnabled`, `TlsCertificatePath`, and any PKCS#12 password. Every peer needs a certificate with a valid identity for the name/address used; the operating system must trust the certificate chain. TLS is mutual and does not fall back to plaintext.
- Set `MaxMessageSize` and `MaxDecompressedMessageSize` to suitable caps for the application. A decompressor should implement `ILimitedSocketMessageCompressor` so its output limit is enforced during expansion.
- Keep secrets out of source control and use user secrets, environment variables, or a secret provider.

## Safe API use

- Resolve `IConnectionManager` from host DI. Do not construct `SocketManager` directly in ordinary applications.
- Keep and reuse returned `ISocketManager` objects while a connection is active. Close them with `CloseConnection` or stop the host.
- Await all send and connection tasks. Request/response sends use correlation IDs and the configured timeout; do not assume one request at a time.
- Use command names containing only 1–16 printable ASCII characters.
- Treat a null request response as no usable response (for example, timeout); handle transport exceptions as failures.
- Use a single application-level contract for a command name and response type. The protocol does not negotiate serializers, command schemas, compression, or encryption.
- Avoid logging message secrets, AES keys, TLS passwords, or full credential-bearing configuration.

## Generation/maintenance rules

When generating code, do not invent methods such as `Connect`, `SendAsync`, `WithTls`, or cancellation-token overloads that are absent from this API. Use the exact signatures in `API_REFERENCE.md`. TLS is configured via `SocketConfiguration`; AES remains a separate optional payload layer. Do not silently downgrade settings or add fallback behavior. For non-.NET peers, implement the byte-level contract in `PROTOCOL.md`, especially canonical UUID byte order and the AES-GCM envelope.

## Package verification

A consuming application should restore and build against .NET 10 with package versions pinned consistently. For a protocol migration, update every communicating peer together and validate request/response, bodyless, large frame, TLS trust, and configured compression/encryption cases.
