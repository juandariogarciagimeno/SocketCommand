# TLS transport proof of concept

Branch: `poc/tls-transport`.

This proof of concept demonstrates that the existing length-prefixed protocol and request correlation can run over authenticated `SslStream` connections. `SocketManager` now has an internal constructor that accepts a `Stream`; the current public construction path still uses `TcpClient.GetStream()`.

`Tests/SocketCommand.UnitTest/TlsTransportPocTest.cs` creates a loopback TCP pair, generates a short-lived self-signed server certificate, pins its thumbprint on the client, performs a TLS 1.2/1.3 handshake, and exchanges a request and response through two `SocketManager` instances.

This is not yet a production TLS option. `SocketHost` and `ConnectionManager` do not load certificates or perform TLS handshakes. Before integrating TLS, the production design still needs configuration for server certificates and client trust, certificate rotation/reload behavior, handshake timeout and cancellation, and a policy for requiring or optionally enabling TLS. The self-signed certificate and thumbprint pinning in the test are test-only.
