# Changelog

All notable changes to SocketCommand are documented here.

## [2.0.0] - 2026-12-19

### Added

- Defined TCP wire protocol v2 with a 4-byte big-endian frame length, fixed 36-byte command header, explicit `SC` marker and protocol version, message kinds, and correlation IDs encoded in canonical UUID byte order. The full contract is in `PROTOCOL.md`.
- Added request/response correlation that supports multiple in-flight requests on a connection, serialized frame writes, bounded frame/decompressed sizes, and validation for protocol headers and configuration.
- Added mutually authenticated TLS for peer-to-peer connections. Every instance can accept and initiate TLS connections; certificate chain and hostname trust follow the operating system policy, and TLS does not downgrade to plaintext.
- Added asynchronous UDP discovery validation and connection lifecycle handling, including graceful close, cancellation, and handshake timeouts.
- Added validated, compiled command-handler adapters and transport metrics for active connections, connection counts, and sent/received frames.
- Added extensive unit and TLS integration coverage. The suite currently contains 96 tests.
- Added `API_REFERENCE.md`, `AI_INTEGRATION.md`, and `PROTOCOL.md`; all three are included in each NuGet package. Assemblies also ship XML documentation.
- Added local-development certificate and secret generation for both console peers.

### Changed

- Retargeted all projects and packages to .NET 10. Updated Microsoft.Extensions dependencies to 10.0.16, Microsoft.NET.Test.Sdk to 18.13.0, and NUnit3TestAdapter to 6.4.0.
- Aligned `SocketCommand.Abstractions`, `SocketCommand.Hosting`, and `SocketCommand.Compression.7Zip` to NuGet version 2.0.0.
- Changed the wire protocol to version 2. Previous unversioned frames and protocol v1 are rejected; update communicating peers together. Protocol v2 uses canonical UUID byte order for interoperability.
- Kept AES-GCM as an optional message-level encryption layer that can be used independently of TLS. AES keys and UDP discovery secrets are now required when their features are enabled and must be provided through protected configuration.
- Removed static secrets from checked-in library and example settings. Development credentials are generated locally.
- Made 7Zip engine implementation types internal. The supported public compression surface is the builder extension, `SevenZipMessageCompressor`, and the documented `SevenZipCompressor` methods.

### Fixed

- Corrected TCP stream framing for fragmented and coalesced reads, rejected invalid or oversized frames, and prevented concurrent writes from interleaving.
- Prevented request responses from being matched to the wrong call and improved behavior when peers close, time out, or cancel during connection setup or shutdown.
- Hardened AES-GCM message processing and bounded decompression to reduce malformed-message and excessive-memory risks.
- Validated command handler shapes during registration rather than invoking arbitrary delegates dynamically for each message.
