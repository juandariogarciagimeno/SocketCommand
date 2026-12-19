namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Core;
using SocketCommand.Hosting.Defaults;
using SocketCommand.Hosting.Models;
using SocketCommand.UnitTest.Models;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

[TestFixture]
public class TlsConnectionManagerIntegrationTest
{
    [Test]
    public async Task Connection_manager_accepts_and_initiates_mutually_authenticated_tls_connections()
    {
        using var clientIdentity = TestIdentity.Create();
        using var serverIdentity = TestIdentity.Create();
        using var handshakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var clientConfiguration = CreateConfiguration(clientIdentity, serverIdentity.Thumbprint);
        var serverConfiguration = CreateConfiguration(serverIdentity, clientIdentity.Thumbprint);
        using var clientServices = CreateServiceProvider(clientConfiguration);
        using var serverServices = CreateServiceProvider(serverConfiguration, new Command
        {
            Name = "ask",
            Handler = new Func<ISocketManager, Task>(socket => socket.Send("reply", DecoratedObject.Example)),
        });
        var clientManager = (ConnectionManager)clientServices.GetRequiredService<IConnectionManager>();
        var serverManager = (ConnectionManager)serverServices.GetRequiredService<IConnectionManager>();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var acceptedConnection = AcceptAndAuthenticateAsync(listener, serverManager, handshakeTimeout.Token);
            var outgoingConnection = await clientManager.ConnectTo(IPAddress.Loopback.ToString(), endpoint.Port);
            Assert.That(outgoingConnection, Is.Not.Null);

            var incomingConnection = await acceptedConnection.WaitAsync(handshakeTimeout.Token);
            var response = await outgoingConnection!.Send<DecoratedObject>("ask");

            Assert.That(response, Is.Not.Null);
            Assert.That(response!.IntValue, Is.EqualTo(DecoratedObject.Example.IntValue));

            await clientManager.CloseConnection(outgoingConnection);
            await WaitUntilAsync(() => serverManager.Connections.Count == 0, TimeSpan.FromSeconds(3));
            Assert.That(clientManager.Connections, Is.Empty);
            Assert.That(serverManager.Connections, Is.Empty);
            Assert.That(incomingConnection, Is.Not.Null);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<ISocketManager> AcceptAndAuthenticateAsync(TcpListener listener, ConnectionManager manager, CancellationToken cancellationToken)
    {
        var client = await listener.AcceptTcpClientAsync(cancellationToken);
        return await manager.BeginSocketAsync(client, cancellationToken);
    }

    private static SocketConfiguration CreateConfiguration(TestIdentity identity, string trustedPeerThumbprint)
    {
        return new SocketConfiguration
        {
            Port = 0,
            Timeout = 5000,
            KeepAlivePeriod = 60_000,
            KeepAliveThreshold = 100,
            MaxMessageSize = 1024 * 1024,
            TlsEnabled = true,
            TlsCertificatePath = identity.Path,
            TlsCertificatePassword = identity.Password,
            TrustedPeerCertificateThumbprints = [trustedPeerThumbprint],
        };
    }

    private static ServiceProvider CreateServiceProvider(SocketConfiguration configuration, Command? command = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<ISocketMessageSerializer, DefaultSocketMessageSerializer>()
            .AddSingleton<DefaultMessageProcessor>()
            .AddSingleton<IConnectionManager>(provider => new ConnectionManager(
                Options.Create(configuration),
                provider,
                provider.GetRequiredService<ILogger<IConnectionManager>>()));
        if (command is not null)
        {
            services.AddSingleton(command);
        }

        return services.BuildServiceProvider();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
    }

    private sealed class TestIdentity : IDisposable
    {
        private TestIdentity(string path, string password, string thumbprint)
        {
            Path = path;
            Password = password;
            Thumbprint = thumbprint;
        }

        public string Path { get; }

        public string Password { get; }

        public string Thumbprint { get; }

        public static TestIdentity Create()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            var usages = new OidCollection
            {
                new("1.3.6.1.5.5.7.3.1"),
                new("1.3.6.1.5.5.7.3.2"),
            };
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, true));
            var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
            subjectAlternativeNames.AddDnsName("localhost");
            request.CertificateExtensions.Add(subjectAlternativeNames.Build());

            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
            var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"socketcommand-{Guid.NewGuid():N}.pfx");
            var bundle = certificate.Export(X509ContentType.Pfx, password);
            try
            {
                File.WriteAllBytes(path, bundle);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bundle);
            }

            return new TestIdentity(path, password, certificate.GetCertHashString(HashAlgorithmName.SHA256));
        }

        public void Dispose()
        {
            if (File.Exists(Path))
            {
                File.Delete(Path);
            }
        }
    }
}
