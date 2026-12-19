namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Core;
using SocketCommand.Hosting.Defaults;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

[TestFixture]
public class TlsConnectionManagerIntegrationTest
{
    [Test]
    public void Connection_manager_rejects_a_peer_certificate_not_trusted_by_the_current_user()
    {
        using var clientIdentity = TestIdentity.Create();
        using var serverIdentity = TestIdentity.Create();
        // Neither self-signed identity is installed in a trust store, so policy validation rejects the peer.
        using var handshakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var clientServices = CreateServiceProvider(CreateConfiguration(clientIdentity));
        using var serverServices = CreateServiceProvider(CreateConfiguration(serverIdentity));
        var clientManager = (ConnectionManager)clientServices.GetRequiredService<IConnectionManager>();
        var serverManager = (ConnectionManager)serverServices.GetRequiredService<IConnectionManager>();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var acceptedConnection = AcceptAndAuthenticateAsync(listener, serverManager, handshakeTimeout.Token);
            var outgoingConnection = clientManager.ConnectTo("localhost", endpoint.Port);
            var connectionAttempts = Task.WhenAll(new Task[] { outgoingConnection, acceptedConnection });

            var failure = Assert.CatchAsync<Exception>(async () => await connectionAttempts.WaitAsync(handshakeTimeout.Token));

            Assert.That(failure, Is.Not.Null);
            Assert.That(ContainsAuthenticationFailure(failure!), Is.True);
            Assert.That(clientManager.Connections, Is.Empty);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Test]
    public async Task Incoming_tls_handshake_is_canceled_and_does_not_create_a_connection()
    {
        using var serverIdentity = TestIdentity.Create();
        using var serverServices = CreateServiceProvider(CreateConfiguration(serverIdentity));
        var serverManager = (ConnectionManager)serverServices.GetRequiredService<IConnectionManager>();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var connectTask = client.ConnectAsync(endpoint.Address, endpoint.Port);
            var acceptedClient = await listener.AcceptTcpClientAsync();
            await connectTask;

            using var handshakeCancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            var handshake = serverManager.BeginSocketAsync(acceptedClient, handshakeCancellation.Token);

            Assert.ThrowsAsync<OperationCanceledException>(async () => await handshake.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.That(serverManager.Connections, Is.Empty);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static bool ContainsAuthenticationFailure(Exception exception)
    {
        if (exception is AuthenticationException)
        {
            return true;
        }

        if (exception is AggregateException aggregate && aggregate.InnerExceptions.Any(ContainsAuthenticationFailure))
        {
            return true;
        }

        return exception.InnerException is not null && ContainsAuthenticationFailure(exception.InnerException);
    }

    private static async Task<ISocketManager> AcceptAndAuthenticateAsync(TcpListener listener, ConnectionManager manager, CancellationToken cancellationToken)
    {
        var client = await listener.AcceptTcpClientAsync(cancellationToken);
        return await manager.BeginSocketAsync(client, cancellationToken);
    }

    private static SocketConfiguration CreateConfiguration(TestIdentity identity)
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
        };
    }

    private static ServiceProvider CreateServiceProvider(SocketConfiguration configuration)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<ISocketMessageSerializer, DefaultSocketMessageSerializer>()
            .AddSingleton<DefaultMessageProcessor>()
            .AddSingleton<IConnectionManager>(provider => new ConnectionManager(
                Options.Create(configuration),
                provider,
                provider.GetRequiredService<ILogger<IConnectionManager>>()));
        return services.BuildServiceProvider();
    }

    private sealed class TestIdentity : IDisposable
    {
        private TestIdentity(string path, string password, X509Certificate2 certificate)
        {
            Path = path;
            Password = password;
            Certificate = certificate;
        }

        public string Path { get; }

        public string Password { get; }

        public X509Certificate2 Certificate { get; }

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

            var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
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

            return new TestIdentity(path, password, certificate);
        }

        public void Dispose()
        {
            Certificate.Dispose();
            if (File.Exists(Path))
            {
                File.Delete(Path);
            }
        }
    }
}
