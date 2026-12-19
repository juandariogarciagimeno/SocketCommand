# TLS transport

Branch: `poc/tls-transport`.

This branch integrates mutually authenticated TLS into the TCP transport while preserving the peer-to-peer model: every instance can both accept incoming connections and initiate outgoing connections. Each side presents its configured identity certificate and validates the other side against a configured SHA-256 certificate pin. TLS 1.2 and TLS 1.3 are enabled; the TLS handshake is bounded by the configured `Timeout`.

## Configuration

Set these options on every participating instance:

```json
{
  "SocketCommand": {
    "TlsEnabled": true,
    "TlsCertificatePath": "certificates/peer.pfx",
    "TrustedPeerCertificateThumbprints": [
      "SHA256_THUMBPRINT_OF_PEER_CERTIFICATE"
    ]
  }
}
```

Provide `TlsCertificatePassword` using a secret configuration provider or environment variable. Do not put the password in committed settings files. Relative certificate paths resolve from the application's output directory. The certificate bundle must include a private key. Since each instance uses its certificate both when accepting and initiating connections, certificates should allow both TLS server and client authentication. Add every expected peer's SHA-256 certificate thumbprint to the local trust list. Thumbprints can contain spaces or colons.

The handshake fails if TLS is enabled on one side and not the other, or if either peer is not in the local trust list. This implementation does not fall back to plaintext. Certificate pinning trusts the exact certificate and checks its validity dates; it does not use CA-chain validation or revocation checking. Rotating a peer certificate requires updating the pins on the other peers.

`TlsTransportPocTest` retains a loopback test that constructs `SslStream` directly and verifies that the framed protocol and correlation IDs operate over TLS. Configuration validation tests cover required identity and trust settings. `SocketManager`'s internal stream constructor lets the TLS handshake layer supply the authenticated stream while the public TCP construction path retains its existing default.

TLS protects the transport. AES-GCM message encryption remains available independently through `WithAESEncryption()`; enabling both applies AES-GCM to messages inside the TLS connection.
