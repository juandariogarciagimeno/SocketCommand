# SocketCommand 2.0.0 API reference

This is the supported public API reference for SocketCommand 2.0.0. The NuGet packages target .NET 10. XML API documentation is also emitted with each assembly.

## Package map

- `SocketCommand.Abstractions`: message attributes, connection/manager contracts, serialization/compression/encryption contracts, and host builder contract.
- `SocketCommand.Hosting`: host registration, TCP peer management, TLS, configuration, built-in serialization, AES-GCM, and metrics.
- `SocketCommand.Compression.7Zip`: optional LZMA compression provider and builder extension.

## Main application API

### Registering the host

`SocketCommand.Hosting.DependencyContainer` exposes these extension methods:

- `AddSocketCommand(this IHostApplicationBuilder builder) -> ISocketHostBuilder`: registers the socket background host and default services. Configure it through the returned builder.
- `AddSocketCommand(this IHostBuilder builder, Action<ISocketHostBuilder> configure) -> IHostBuilder`: registers and configures SocketCommand during host service registration.

Example:

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.AddSocketCommand()
    .WithCommand("ping", async (ISocketManager peer) => await peer.Send("pong"));
var host = builder.Build();
await host.StartAsync();
var connections = host.Services.GetRequiredService<IConnectionManager>();
```

### `ISocketHostBuilder`

Fluent configuration methods; every method returns the same builder contract.

- `WithCommand(string command, Delegate handler)`: registers an inbound command handler. Supported handler parameter and return shapes are validated at registration time; the actual handlers determine the accepted forms. Use async handlers for network work. Command names on the wire are 1–16 printable ASCII characters.
- `WithSerialization<TSerializer>() where TSerializer : class, ISocketMessageSerializer`: replaces the default serializer.
- `WithCompression<TCompressor>() where TCompressor : class, ISocketMessageCompressor`: registers a message compressor.
- `WithEncryption<TEncryptor>() where TEncryptor : class, ISocketMessageEncryption`: registers a message encryption provider.
- `WithAESEncryption()`: registers the built-in AES-GCM provider. Configure a shared Base64 AES key in `SocketConfiguration.AESKey`.
- `WithUdpDiscovery()`: registers UDP discovery. Configure the same non-empty `UdpSecret` and port on peers.

### `IConnectionManager`

Resolve this singleton from dependency injection to create and manage duplex connections.

- `Connections`: snapshot collection of active `ISocketManager` peers.
- `GetById(Guid id) -> ISocketManager`: gets the active connection with that ID; throws if absent.
- `ConnectTo(string address, int port) -> Task<ISocketManager?>`: starts an outbound TCP connection; with TLS enabled it performs TLS authentication before returning.
- `CloseConnection(ISocketManager socket) -> Task`: performs the protocol close and disposes that peer.
- `Discover(int? port = null, TimeSpan? timeout = null) -> Task<List<DiscoveryResult>>`: sends a UDP discovery request and collects matching peers. Defaults are the configured UDP port and five seconds; `timeout` must be positive.

`DiscoveryResult` exposes `Address` (remote IP address string) and `Port` (remote TCP listening port).

### `ISocketManager`

One instance represents one full-duplex TCP peer. `Id` is the local connection identifier.

- `Send<T>(string command, T data) -> Task`: sends a command without waiting for a response.
- `Send(string command) -> Task`: sends a command with no body and does not wait for a response.
- `Send<TReq,TRes>(string command, TReq data) -> Task<TRes?>`: sends a request and waits for its correlated response up to `SocketConfiguration.Timeout`.
- `Send<TRes>(string command) -> Task<TRes?>`: sends a bodyless request and waits for its correlated response.

Request handlers return a value to produce a response. Use a request/response overload only when the remote handler is designed to return the requested response type. A timeout yields the API's nullable/default response behavior; transport/serialization errors may fault the task.

## Message types and extension contracts

- `[SocketMessage]` (`SocketMessageAttribute`) marks a class supported by the built-in serializer.
- `[Order(int order)]` (`OrderAttribute`) fixes the property serialization order; define the same order on both peers. Its `Order` property is settable.
- `ISocketMessageSerializer`: `Serialize(object) -> byte[]`; `Deserialize(byte[], Type) -> object?`.
- `ISocketMessageCompressor`: `Compress(byte[]) -> byte[]`; `Decompress(byte[]) -> byte[]`.
- `ILimitedSocketMessageCompressor : ISocketMessageCompressor`: adds `Decompress(byte[], int maxOutputSize) -> byte[]`. Implement this to enforce a decompression bound during expansion.
- `ISocketMessageEncryption`: `Encrypt(byte[]) -> Task<byte[]>`; `Decrypt(byte[]) -> Task<byte[]>`. Custom encryption must authenticate ciphertext and use a safe per-message nonce strategy.

All options must be compatible on both peers. The send pipeline serializes the body, prepends the protocol header, then compresses and encrypts the combined message. Receive processing decrypts and decompresses before parsing the header and deserializing the body. TLS is separate and can be used with or without AES-GCM.

## Configuration: `SocketConfiguration`

Bind this public options type from configuration section `SocketCommand`. Settings and defaults:

| Property | Default | Description |
|---|---:|---|
| `Port` | `0` | TCP listen port; zero asks the OS for an available port. |
| `UdpPort` | `5052` | UDP discovery port. |
| `Timeout` | `5000` ms | Request/response wait timeout. |
| `KeepAlivePeriod` | `30000` ms | Keepalive interval. |
| `KeepAliveThreshold` | `10` | Failed keepalive threshold before closing. |
| `UdpSecret` | `null` | Shared secret; required if discovery is enabled. |
| `BufferSize` | `1024` | Socket read buffer. |
| `MaxMessageSize` | `4194304` bytes | Encoded frame payload cap including header, excluding 4-byte length prefix. |
| `MaxDecompressedMessageSize` | `16777216` bytes | Decompressed payload limit. |
| `AESKey` | `null` | Base64 16/24/32-byte AES key; required when built-in AES-GCM is enabled. |
| `AESIV` | `null` | Legacy setting retained for binding compatibility; ignored by AES-GCM. |
| `TlsEnabled` | `false` | Require TLS for all TCP connections. |
| `TlsCertificatePath` | `null` | Path to this peer's PKCS#12 certificate bundle. Required with TLS. |
| `TlsCertificatePassword` | `null` | PKCS#12 password. Supply from a secret provider. |

Options are validated at host startup. Settings such as `UdpSecret`, `AESKey`, and certificate passwords belong in a protected configuration source.

## Built-in implementations

- `SocketCommand.Hosting.Core.SocketHostBuilder`: concrete implementation of `ISocketHostBuilder`; normally obtained through `AddSocketCommand`.
- `SocketCommand.Hosting.Core.SocketHost`: hosted background service that accepts TCP connections; normally managed by `IHost`.
- `SocketCommand.Hosting.Core.SocketManager`: low-level public `ISocketManager` implementation and `IDisposable`; normally use the manager from `IConnectionManager` rather than constructing this type directly.
- `SocketCommand.Hosting.Defaults.DefaultSocketMessageSerializer`: built-in serializer for `[SocketMessage]` types.
  - `Serialize<T>(T)`, `Serialize(object)`, and `Deserialize(byte[], Type)` implement the serializer contract.
- `SocketCommand.Hosting.Defaults.DefaultSocketMessageAESEncryption`: built-in AES-GCM implementation, configured from options.
  - Constructor: `DefaultSocketMessageAESEncryption(IOptions<SocketConfiguration>)`.
  - `Encrypt(byte[])` and `Decrypt(byte[])` return `Task<byte[]>`; the envelope is documented in `PROTOCOL.md`.
- The `SocketCommand` diagnostics meter exposes active connections, opened/closed connection counters, and sent/received frame counters through `System.Diagnostics.Metrics`.
- `SocketCommand.Compression._7Zip.DependencyContainer.With7ZipCompression(ISocketHostBuilder)`: extension for enabling 7Zip compression.
- `SocketCommand.Compression._7Zip.SevenZipMessageCompressor`: built-in LZMA provider implementing `ILimitedSocketMessageCompressor`.
- `SocketCommand.Compression._7Zip.SevenZipCompressor`: low-level static compression API exposed by the package; application code should prefer `SevenZipMessageCompressor` through the builder.
  - `CompressLZMA(byte[])`, `DecompressLZMA(byte[])`, and `DecompressLZMA(byte[], int maxOutputSize)`.

The 7Zip compression engine types are implementation details and are internal in version 2.0.0. `SevenZipCompressor` remains public for callers who need the low-level byte-array API.

`SocketManager` exposes a public constructor `SocketManager(TcpClient, IServiceProvider, Guid, SocketConfiguration, CancellationToken connectionCancellationToken = default)`, `ReceiveAsync(CancellationToken cancellationToken = default) -> Task<byte[]?>`, and `Dispose()`. It is a low-level implementation; the normal lifecycle is owned by `IConnectionManager`.

`SocketHost` is a public `BackgroundService` with constructor `SocketHost(IOptions<SocketConfiguration>, IConnectionManager, ILogger<SocketHost>)` and overrides `Dispose()`. It is normally managed by `IHost`.

## Public assembly types not normally needed by consumers

`SocketCommand.Hosting.Models.Command` and the concrete `SocketHostBuilder`, `SocketHost`, and `SocketManager` types are public implementation types. Prefer `ISocketHostBuilder`, `IConnectionManager`, and `ISocketManager` in application code.

## Wire contract

See [PROTOCOL.md](PROTOCOL.md) in this documentation set for exact bytes, framing, command kinds, correlation IDs, AES-GCM envelope, UDP discovery, and the v1-to-v2 migration rule.
