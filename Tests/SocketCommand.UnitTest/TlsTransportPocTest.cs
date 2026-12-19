namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Core;
using SocketCommand.Hosting.Defaults;
using SocketCommand.Hosting.Models;
using SocketCommand.UnitTest.Models;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

/// <summary>
/// Experimental proof that the existing framed protocol can run over an authenticated TLS stream.
/// This does not yet configure TLS in SocketHost or ConnectionManager.
/// </summary>
[TestFixture]
public class TlsTransportPocTest
{
    [Test]
    public void Peer_certificate_validation_requires_matching_sha256_pin()
    {
        using var certificate = CreateServerCertificate();
        var correctPin = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var incorrectPin = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        Assert.That(TlsPeerCertificateValidator.IsTrusted(certificate, [correctPin]), Is.True);
        Assert.That(TlsPeerCertificateValidator.IsTrusted(certificate, [incorrectPin]), Is.False);
        Assert.That(TlsPeerCertificateValidator.IsTrusted(null, [correctPin]), Is.False);
    }

    [Test]
    public async Task Socket_manager_exchanges_correlated_messages_over_tls_streams()
    {
        using var certificate = CreateServerCertificate();
        var (client, peer) = await CreateConnectedClientsAsync();
        using var clientOwner = client;
        using var peerOwner = peer;
        using var handshakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        using var clientTls = new SslStream(
            client.GetStream(),
            leaveInnerStreamOpen: false,
            (_, remoteCertificate, _, _) => remoteCertificate is not null &&
                string.Equals(remoteCertificate.GetCertHashString(), certificate.GetCertHashString(), StringComparison.OrdinalIgnoreCase));
        using var serverTls = new SslStream(peer.GetStream(), leaveInnerStreamOpen: false);

        await Task.WhenAll(
            clientTls.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                },
                handshakeTimeout.Token),
            serverTls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                },
                handshakeTimeout.Token));

        using var clientLifetime = new CancellationTokenSource();
        using var serverLifetime = new CancellationTokenSource();
        using var clientServices = CreateServiceProvider();
        using var serverServices = CreateServiceProvider(new Command
        {
            Name = "ask",
            Handler = new Func<ISocketManager, Task>(socket => socket.Send("reply", DecoratedObject.Example)),
        });
        using var clientManager = CreateSocketManager(client, clientServices, clientLifetime.Token, clientTls);
        using var serverManager = CreateSocketManager(peer, serverServices, serverLifetime.Token, serverTls);

        var clientLoop = clientManager.Start(clientLifetime.Token);
        var serverLoop = serverManager.Start(serverLifetime.Token);

        var response = await clientManager.Send<DecoratedObject>("ask");

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.IntValue, Is.EqualTo(DecoratedObject.Example.IntValue));

        clientLifetime.Cancel();
        serverLifetime.Cancel();
        await Task.WhenAll(clientLoop, serverLoop).WaitAsync(TimeSpan.FromSeconds(3));
    }

    private static X509Certificate2 CreateServerCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
        subjectAlternativeNames.AddDnsName("localhost");
        request.CertificateExtensions.Add(subjectAlternativeNames.Build());
        using var generatedCertificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var certificateBundle = generatedCertificate.Export(X509ContentType.Pfx, password);
        try
        {
            // Schannel needs a persisted key handle for server authentication on Windows.
            return new X509Certificate2(certificateBundle, password, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(certificateBundle);
        }
    }

    private static ServiceProvider CreateServiceProvider(Command? command = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<ISocketMessageSerializer, DefaultSocketMessageSerializer>()
            .AddSingleton<DefaultMessageProcessor>()
            .AddSingleton(Mock.Of<IConnectionManager>());
        if (command is not null)
        {
            services.AddSingleton(command);
        }

        return services.BuildServiceProvider();
    }

    private static SocketManager CreateSocketManager(TcpClient client, IServiceProvider serviceProvider, CancellationToken lifetime, SslStream tlsStream)
    {
        var configuration = new SocketConfiguration
        {
            MaxMessageSize = 1024 * 1024,
            KeepAlivePeriod = 60_000,
        };

        return new SocketManager(client, serviceProvider, Guid.NewGuid(), configuration, lifetime, tlsStream);
    }

    private static async Task<(TcpClient Client, TcpClient Peer)> CreateConnectedClientsAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var client = new TcpClient();
            var connectTask = client.ConnectAsync(endpoint.Address, endpoint.Port);
            var peer = await listener.AcceptTcpClientAsync();
            await connectTask;
            return (client, peer);
        }
        finally
        {
            listener.Stop();
        }
    }
}
