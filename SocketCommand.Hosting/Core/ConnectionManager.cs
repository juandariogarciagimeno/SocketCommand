// --------------------------------------------------------------------------------------------------
// <copyright file="ConnectionManager.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Abstractions.Models;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Defaults;
using SocketCommand.Hosting.Models;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

/// <summary>
/// Connection Manager for TCP Connections and UDP discovery.
/// </summary>
internal class ConnectionManager : IConnectionManager, IDisposable
{
    private readonly ConcurrentDictionary<Guid, Connection> connections = new();
    private readonly IServiceProvider serviceProvider;
    private readonly SocketConfiguration config;
    private readonly DefaultMessageProcessor processor;
    private readonly ILogger<IConnectionManager> logger;
    private readonly X509Certificate2? localCertificate;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectionManager"/> class.
    /// </summary>
    /// <param name="config">Socket Configuration.</param>
    /// <param name="sp">ServiceProvider.</param>
    /// <param name="logger">Logger.</param>
    public ConnectionManager(IOptions<SocketConfiguration> config, IServiceProvider sp, ILogger<IConnectionManager> logger)
    {
        this.config = config.Value;
        this.serviceProvider = sp;
        this.processor = sp.GetRequiredService<DefaultMessageProcessor>();
        this.logger = logger;
        if (this.config.TlsEnabled)
        {
            localCertificate = new X509Certificate2(
                TlsCertificatePathResolver.Resolve(this.config.TlsCertificatePath!),
                this.config.TlsCertificatePassword,
                X509KeyStorageFlags.UserKeySet);
            if (!localCertificate.HasPrivateKey)
            {
                localCertificate.Dispose();
                throw new InvalidOperationException("The configured TLS certificate must include its private key.");
            }
        }
    }

    /// <summary>
    /// Gets a list of active connections.
    /// </summary>
    public IReadOnlyCollection<ISocketManager> Connections => connections.Values.Select(c => c.Socket).ToList();

    /// <summary>
    /// Gets a connection by id.
    /// </summary>
    /// <param name="id">ID of the connection.</param>
    /// <returns>The ISocketManager.</returns>
    public ISocketManager GetById(Guid id)
    {
        if (connections.TryGetValue(id, out var conn))
        {
            return conn.Socket;
        }

        throw new KeyNotFoundException($"Connection with id {id} not found.");
    }

    /// <summary>
    /// Closes the specified connection and communicates to the connected peer the closing.
    /// </summary>
    /// <param name="socket">Connection to close.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    public async Task CloseConnection(ISocketManager socket)
    {
        if (connections.TryRemove(socket.Id, out var conn))
        {
            SocketCommandMetrics.ConnectionClosed();
            logger.LogInformation("Removing connection with id {id}", socket.Id);
            try
            {
                using var gracefulShutdown = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Clamp(config.Timeout, 100, 1000)));
                await conn.Socket.SendInternal("disconnect", gracefulShutdown.Token);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not send a disconnect notification for {id}.", socket.Id);
            }
            finally
            {
                try
                {
                    conn.CancelToken.Cancel();
                }
                finally
                {
                    try
                    {
                        conn.Socket.Dispose();
                    }
                    finally
                    {
                        conn.CancelToken.Dispose();
                    }
                }
            }
        }
    }

    /// <summary>
    /// Connects to a remote socket.
    /// </summary>
    /// <param name="address">Address to connect to.</param>
    /// <param name="port">Port to  connect to.</param>
    /// <returns>A <see cref="ISocketManager"/> with the stablished connection.</returns>
    public async Task<ISocketManager?> ConnectTo(string address, int port)
    {
        logger.LogInformation("Trying to connect to {ip}:{port}", address, port);

        TcpClient socket = new TcpClient();
        Stream? transportStream = null;
        using var connectTimeout = new CancellationTokenSource(config.Timeout);
        try
        {
            await socket.ConnectAsync(address, port, connectTimeout.Token);
            transportStream = socket.GetStream();
            if (config.TlsEnabled)
            {
                var tlsStream = CreateTlsStream(transportStream);
                transportStream = tlsStream;
                await tlsStream.AuthenticateAsClientAsync(CreateClientAuthenticationOptions(address), connectTimeout.Token);
            }

            logger.LogInformation("Connected to {ip}:{port}. Initializing socket loop.", address, port);
            return BeginSocket(socket, transportStream!);
        }
        catch
        {
            transportStream?.Dispose();
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Discovers UDP Servers sharing the configured secret key.
    /// </summary>
    /// <param name="port">Port to scan.</param>
    /// <param name="timeout">Timeout to complete the scan.</param>
    /// <returns>A List of <see cref="DiscoveryResult"/>.</returns>
    public async Task<List<DiscoveryResult>> Discover(int? port = null, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(config.UdpSecret))
        {
            throw new InvalidOperationException($"{nameof(SocketConfiguration.UdpSecret)} must be configured before using UDP discovery.");
        }

        port ??= config.UdpPort;
        timeout ??= TimeSpan.FromSeconds(5);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Discovery timeout must be greater than zero.");
        }

        using UdpClient udpClient = new UdpClient()
        {
            EnableBroadcast = true,
        };

        List<DiscoveryResult> found = [];

        try
        {
            logger.LogInformation("Starting UDP discovery on port {port}", port);

            var request = new DiscoveryRequest
            {
                SecretKey = config.UdpSecret,
            };

            byte[] data = await processor.Serialize(request);

            IPEndPoint endPoint = new IPEndPoint(IPAddress.Broadcast, port.Value);
            await udpClient.SendAsync(data, data.Length, endPoint);

            using var timeoutCancellation = new CancellationTokenSource(timeout.Value);
            HashSet<string> discoveredEndpoints = [];
            while (!timeoutCancellation.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try
                {
                    result = await udpClient.ReceiveAsync(timeoutCancellation.Token);
                }
                catch (OperationCanceledException) when (timeoutCancellation.IsCancellationRequested)
                {
                    break;
                }

                var res = await processor.Deserialize<DiscoveryResponse>(result.Buffer);

                if (res is DiscoveryResponse response && response.TcpPort is > 0 and <= 65535)
                {
                    var address = result.RemoteEndPoint.Address.ToString();
                    var endpointKey = $"{address}:{response.TcpPort}";
                    if (discoveredEndpoints.Add(endpointKey))
                    {
                        found.Add(new DiscoveryResult
                        {
                            Address = address,
                            Port = response.TcpPort,
                        });

                        logger.LogInformation("Found server at {ip}:{port}", address, response.TcpPort);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error during UDP discovery: {message}", ex.Message);
            return [];
        }

        return found;
    }

    /// <summary>
    /// Begins a new socket connection.
    /// </summary>
    /// <param name="client">TcpClient.</param>
    /// <returns>a <see cref="ISocketManager"/>.</returns>
    internal ISocketManager BeginSocket(TcpClient client)
    {
        return BeginSocket(client, client.GetStream());
    }

    /// <summary>
    /// Authenticates an accepted peer and starts its socket processing loop.
    /// </summary>
    /// <param name="client">Accepted TCP client.</param>
    /// <param name="cancellationToken">Host shutdown token.</param>
    /// <returns>The established socket manager.</returns>
    internal async Task<ISocketManager> BeginSocketAsync(TcpClient client, CancellationToken cancellationToken)
    {
        Stream? transportStream = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            transportStream = client.GetStream();
            if (config.TlsEnabled)
            {
                using var handshakeTimeout = new CancellationTokenSource(config.Timeout);
                using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, handshakeTimeout.Token);
                var tlsStream = CreateTlsStream(transportStream);
                transportStream = tlsStream;
                await tlsStream.AuthenticateAsServerAsync(CreateServerAuthenticationOptions(), linkedCancellation.Token);
            }

            return BeginSocket(client, transportStream);
        }
        catch
        {
            transportStream?.Dispose();
            client.Dispose();
            throw;
        }
    }

    private ISocketManager BeginSocket(TcpClient client, Stream transportStream)
    {
        Guid id = Guid.NewGuid();
        CancellationTokenSource tokenSource = new CancellationTokenSource();
        SocketManager s = new SocketManager(client, serviceProvider, id, config, tokenSource.Token, transportStream);
        var connection = new Connection(s, tokenSource);
        if (!connections.TryAdd(id, connection))
        {
            tokenSource.Dispose();
            s.Dispose();
            throw new InvalidOperationException($"A connection with id {id} already exists.");
        }

        SocketCommandMetrics.ConnectionStarted();

        tokenSource.Token.Register(s.Dispose);

        logger.LogInformation("New connection with id {id}", id);

        _ = RunConnectionAsync(id, connection);

        return s;
    }

    private SslStream CreateTlsStream(Stream innerStream)
    {
        return new SslStream(innerStream, leaveInnerStreamOpen: false, (_, certificate, _, policyErrors) =>
            TlsPeerCertificateValidator.IsTrusted(certificate, policyErrors));
    }

    private SslClientAuthenticationOptions CreateClientAuthenticationOptions(string targetHost)
    {
        return new SslClientAuthenticationOptions
        {
            TargetHost = targetHost,
            ClientCertificates = new X509CertificateCollection { localCertificate! },
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.Online,
        };
    }

    private SslServerAuthenticationOptions CreateServerAuthenticationOptions()
    {
        return new SslServerAuthenticationOptions
        {
            ServerCertificate = localCertificate!,
            ClientCertificateRequired = true,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.Online,
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var connection in connections.Values)
        {
            if (connections.TryRemove(connection.Socket.Id, out var removed))
            {
                SocketCommandMetrics.ConnectionClosed();
                try
                {
                    removed.CancelToken.Cancel();
                }
                finally
                {
                    try
                    {
                        removed.Socket.Dispose();
                    }
                    finally
                    {
                        removed.CancelToken.Dispose();
                    }
                }
            }
        }

        localCertificate?.Dispose();
    }

    private async Task RunConnectionAsync(Guid id, Connection connection)
    {
        try
        {
            await connection.Socket.Start(connection.CancelToken.Token);
        }
        catch (OperationCanceledException) when (connection.CancelToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Connection {id} stopped after an error.", id);
        }
        finally
        {
            if (connections.TryRemove(id, out var removed))
            {
                SocketCommandMetrics.ConnectionClosed();
                try
                {
                    removed.CancelToken.Cancel();
                }
                finally
                {
                    try
                    {
                        removed.Socket.Dispose();
                    }
                    finally
                    {
                        removed.CancelToken.Dispose();
                    }
                }
            }
        }
    }
}
