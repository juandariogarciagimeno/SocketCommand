# TLS transport

Originally implemented on `poc/tls-transport`; now integrated into `docs/analisis-mejoras-sockets`.

This branch integrates mutually authenticated TLS into the TCP transport while preserving the peer-to-peer model: every instance can both accept incoming connections and initiate outgoing connections. Each side presents its configured identity certificate. Peer certificate chain and hostname validation are delegated to the operating system's TLS policy and certificate trust stores. TLS 1.2 and TLS 1.3 are enabled; the TLS handshake is bounded by the configured `Timeout`.

## Configuration

Set these options on every participating instance:

```json
{
  "SocketCommand": {
    "TlsEnabled": true,
    "TlsCertificatePath": "certificates/peer.pfx"
  }
}
```

Provide `TlsCertificatePassword` using a secret configuration provider or environment variable. Do not put the password in committed settings files. Relative certificate paths resolve from the application's output directory. The certificate bundle must include a private key. Since each instance uses its certificate both when accepting and initiating connections, certificates should allow both TLS server and client authentication. For production, install the issuing CA or peer certificate into the operating system trust store on every participating machine. The TLS policy also checks certificate validity and the target hostname.

The handshake fails if TLS is enabled on one side and not the other, or if the operating system does not trust the peer's certificate chain or the target hostname does not match. This implementation does not fall back to plaintext. Trust changes and certificate revocation follow the OS TLS policy. Rotating a peer certificate or CA is managed through the OS trust store.

Tests cover rejection of untrusted peers, handshake cancellation, and rejection of TLS policy errors. They do not modify any OS certificate stores. The example certificate-generation script can add its development certificates to the current user's root store; Windows displays a confirmation when trusting each new root certificate. Avoiding that prompt requires using a chain already trusted by the OS or administrator-managed machine trust.

TLS protects the transport. AES-GCM message encryption remains available independently through `WithAESEncryption()`; enabling both applies AES-GCM to messages inside the TLS connection.
