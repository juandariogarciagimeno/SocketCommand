# ⚡ SocketCommand

[![NuGet](https://img.shields.io/nuget/v/SocketCommand.Hosting.svg?style=flat-square)](https://www.nuget.org/packages/SocketCommand.Hosting/)
[![NuGet](https://img.shields.io/nuget/dt/SocketCommand.Hosting.svg?style=flat-square)](https://www.nuget.org/packages/SocketCommand.Hosting/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg?style=flat-square)](https://opensource.org/licenses/MIT)
[![.NET](https://img.shields.io/badge/.NET-10-blueviolet.svg?style=flat-square)](https://dotnet.microsoft.com/)


SocketCommand is a modern, extensible NuGet package that makes **socket-based command communication** simple and powerful in .NET applications.

Built on top of **.NET hosting**, it supports:

- 🔁 Command-based duplex communication
- 🧱 Entity serialization
- 🔒 AES encryption
- 📦 Compression
- 📡 UDP-based peer discovery
- 💉 Dependency Injection-friendly design

---

## 📦 Installation

All packages are version `2.0.0` and target `.NET 10`. See [API_REFERENCE.md](API_REFERENCE.md) for the public API catalogue, [AI_INTEGRATION.md](AI_INTEGRATION.md) for integration guidance intended for AI coding assistants, [PROTOCOL.md](PROTOCOL.md) for the normative wire specification, and [CHANGELOG.md](CHANGELOG.md) for the full v2 change list.

SocketCommand consists of three packages:

| Package | Purpose |
|--------|---------|
| `SocketCommand.Abstractions` | 🎯 Lightweight project with interfaces and attributes. Add this **wherever you define socket-bound entities**. |
| `SocketCommand.Hosting` | 🚀 Core socket server/client logic. Add this to your **startup project**. |
| `SocketCommand.Compression.7Zip` | 🗜️Compress messages using 7Zip/LZMA. Add this to your **startup project**. |

Install via NuGet:

```bash
dotnet add package SocketCommand.Hosting
dotnet add package SocketCommand.Abstractions
dotnet add package SocketCommand.Compression.7Zip
```

---

# ⚙️ Configuration

Define your settings in `appsettings.json`:
```json
{
  "SocketCommand": {
    "Port": 5000,
    "BufferSize": 1024,
    "MaxMessageSize": 4194304,
    "MaxDecompressedMessageSize": 16777216,
    "TlsEnabled": false,
    "TlsCertificatePath": "certificates/peer.pfx",
    "UdpPort": 5052,
    "UdpSecret": "<load-from-a-secret-provider>",
    "AESKey": "<base64-key-from-a-secret-provider>"
  }
}
```

| Property           | Description                                                         |
| ------------------ | ------------------------------------------------------------------- |
| `Port`             | TCP server port. Use `0` for a random port.                         |
| `BufferSize`       | Size of the read buffer. Default: `1024`.                           |
| `MaxMessageSize`   | Maximum encoded TCP frame size in bytes. Default: `4194304` (4 MiB). |
| `MaxDecompressedMessageSize` | Maximum decompressed message size in bytes. Default: `16777216` (16 MiB). |
| `UdpPort`          | Port for UDP discovery.                                             |
| `UdpSecret`        | Shared secret required when `WithUdpDiscovery()` is enabled. No default is provided; it must match on both ends. |
| `AESKey`           | Base64 AES key required when `WithAESEncryption()` is enabled. It must match across peers; a fresh nonce is generated for every message. |
| `TlsEnabled` | Requires mutually authenticated TLS for TCP connections. Default: `false`. |
| `TlsCertificatePath` | Path to this instance's PKCS#12 certificate bundle, including private key. Relative paths resolve from the application's output directory. |
| `TlsCertificatePassword` | Bundle password. Supply it through a secret provider or environment variable. |

Supply `UdpSecret` and `AESKey` through environment variables such as `SocketCommand__UdpSecret` and `SocketCommand__AESKey`, a secret provider, or another protected configuration source. Missing keys are rejected during startup when their feature is enabled. Do not copy the placeholders into settings. `AESKey` must be a Base64-encoded 16, 24, or 32 byte key. `AESIV` is retained for configuration compatibility but is ignored by AES-GCM.

TCP messages use a 4-byte big-endian length prefix. Protocol version 2 starts each fixed command header with the `SC` marker and a version byte, followed by a correlation ID and response marker so multiple requests can be in flight on one connection. Both peers must use the same protocol version; peers using an unversioned header or protocol version 1 are incompatible and rejected.

When TLS is enabled, every instance can still accept incoming connections and initiate outgoing connections. Each instance presents its configured identity certificate in either direction. Peer certificate chain and hostname validation use the operating system's TLS policy and trusted certificate stores. Add `TlsCertificatePassword` through the host's secret configuration provider instead of checking it into `appsettings.json`. AES-GCM message encryption remains independent and can be enabled alongside TLS.

The `SocketCommand` meter exposes active connection count, opened/closed connection counters, and sent/received frame counters through `System.Diagnostics.Metrics`.

### Try the TLS console examples

Generate a different self-signed certificate for each example and install them in the current user's trusted root store:

```powershell
pwsh -File Example/Generate-DevCertificates.ps1 -TrustGeneratedCertificates
```

The script generates shared random secrets for UDP discovery and AES-GCM and writes them with the local TLS settings into each `appsettings.Local.json`. Those files are ignored by Git. The switch installs the two generated self-signed certificates into the current user's trusted root store so the OS TLS policy accepts them. Windows shows its security confirmation when a new root is trusted; this is intentional and the script does not suppress it. To avoid a prompt, use a certificate chain already trusted by the machine or have an administrator deploy the development CA through managed machine policy. The script removes the previous example certificates from that store when regenerating them. Console2 tries UDP discovery first and falls back to `127.0.0.1:5000` for this local demo if broadcast discovery is unavailable. The certificates and generated secrets are for development only.

Terminal 1:

```powershell
dotnet run --project Example/SocketCommand.Console/SocketCommand.Console.csproj
```

Terminal 2:

```powershell
dotnet run --project Example/SocketCommand.Console2/SocketCommand.Console2.csproj
```

Console2 sends one correlated ping by default. To also start the continuous one-way ping echo, run it with `--continuous-ping`:

```powershell
dotnet run --project Example/SocketCommand.Console2/SocketCommand.Console2.csproj -- --continuous-ping
```

---
# 💄 Decorating Entities

Entities that are to be used as commands or responses must be decorated with the `SocketCommandAttribute` and `OrderAttribute`. The order attribute must batch on entities on both ends.

```csharp
[SocketMessage]
public class TestEntity
{
    [Order(1)]
    public int Id { get; set; }

    [Order(2)]
    public string Name { get; set; }
}
```

---

# 🚀 Usage

### Host Initialization

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.AddSocketCommand()
    .With7ZipCompression()
    .WithAESEncryption()
    .WithCommand("ping", async (ISocketManager caller) =>
    {
        Console.WriteLine("ping");
        await caller.Send("ping");
    });

await builder.Build().StartAsync();
```

### Connecting as Client

```csharp
var connectionManager = host.Services.GetRequiredService<IConnectionManager>();
var discoveries = await connectionManager.Discover();

var found = discoveries.FirstOrDefault();
if (found != null)
{
    var connection = await connectionManager.ConnectTo(found.Address, found.Port);
    await connection.Send("testdata", new TestObject { Id = 3, Name = "Test" });
}
```

### Full Example with DI and Logging

```csharp
var builder = Host.CreateDefaultBuilder(args);

builder.AddSocketCommand(sb =>
{
    sb.WithAESEncryption()
      .With7ZipCompression()
      .WithUdpDiscovery()
      .WithCommand("ping", async (ISocketManager caller) =>
      {
          Console.WriteLine("ping");
          await caller.Send("ping");
      })
      .WithCommand("testdata", async (TestObject obj, ILogger<TestObject> logger) =>
      {
          logger.LogInformation("Received: {Id} - {Name}", obj.Id, obj.Name);
      });
});

await builder.Build().StartAsync();
```

# 🧩 Customization

You can plug in your own compression or encryption strategies:

```csharp
builder.AddSocketCommand()
    .WithCompression<CustomCompressor>()
    .WithEncryption<CustomEncryptor>();
```
Implement:

- `ISocketMessageCompressor`
- `ISocketMessageEncryption`

and register them via generics or manual DI.

# 🛠️ Requirements

- .NET 10
- Works in console apps, Windows services, and ASP.NET Core projects
