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

[TestFixture]
public class ConnectionManagerLifecycleTest
{
    [Test]
    public void Discovery_fails_clearly_when_udp_secret_is_missing()
    {
        using var provider = CreateServiceProvider();
        var manager = (ConnectionManager)provider.GetRequiredService<IConnectionManager>();

        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await manager.Discover());

        Assert.That(error!.Message, Does.Contain(nameof(SocketConfiguration.UdpSecret)));
    }

    [Test]
    public async Task Concurrent_closes_remove_a_connection_once_and_leave_no_active_entries()
    {
        var (clients, peers) = await CreateConnectedClientsAsync(6);
        using var provider = CreateServiceProvider();
        var manager = (ConnectionManager)provider.GetRequiredService<IConnectionManager>();
        var sockets = clients.Select(manager.BeginSocket).ToArray();

        await Task.WhenAll(sockets.Select(socket => manager.CloseConnection(socket)));
        await Task.WhenAll(sockets.Select(socket => manager.CloseConnection(socket)));

        Assert.That(manager.Connections, Is.Empty);
        foreach (var peer in peers)
        {
            peer.Dispose();
        }
    }

    [Test]
    public async Task Remote_disconnect_removes_connection_from_manager()
    {
        var (clients, peers) = await CreateConnectedClientsAsync(1);
        using var provider = CreateServiceProvider();
        var manager = (ConnectionManager)provider.GetRequiredService<IConnectionManager>();
        manager.BeginSocket(clients[0]);

        peers[0].Dispose();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (manager.Connections.Count != 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.That(manager.Connections, Is.Empty);
    }

    [Test]
    public async Task Closing_connection_cancels_pending_request_and_removes_connection()
    {
        var (clients, peers) = await CreateConnectedClientsAsync(1);
        using var provider = CreateServiceProvider();
        var manager = (ConnectionManager)provider.GetRequiredService<IConnectionManager>();
        var socket = manager.BeginSocket(clients[0]);

        var pendingRequest = socket.Send<SocketCommand.UnitTest.Models.DecoratedObject>("waiting-response");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var requestFrame = await MessageFrameProtocol.ReadAsync(peers[0].GetStream(), 1024, timeout.Token);
        Assert.That(requestFrame, Is.Not.Null);

        await manager.CloseConnection(socket).WaitAsync(timeout.Token);
        var result = await pendingRequest.WaitAsync(timeout.Token);

        Assert.That(result, Is.Null);
        Assert.That(manager.Connections, Is.Empty);
        peers[0].Dispose();
    }

    private static ServiceProvider CreateServiceProvider()
    {
        var configuration = new SocketConfiguration
        {
            Timeout = 1000,
            KeepAlivePeriod = 60_000,
            MaxMessageSize = 1024,
        };

        return new ServiceCollection()
            .AddLogging()
            .AddSingleton<ISocketMessageSerializer, DefaultSocketMessageSerializer>()
            .AddSingleton<DefaultMessageProcessor>()
            .AddSingleton<IConnectionManager>(services => new ConnectionManager(
                Options.Create(configuration),
                services,
                services.GetRequiredService<ILogger<IConnectionManager>>()))
            .BuildServiceProvider();
    }

    private static async Task<(TcpClient[] Clients, TcpClient[] Peers)> CreateConnectedClientsAsync(int count)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var clients = Enumerable.Range(0, count).Select(_ => new TcpClient()).ToArray();
            var connects = clients.Select(client => client.ConnectAsync(endpoint.Address, endpoint.Port)).ToArray();
            var peers = new TcpClient[count];
            for (var index = 0; index < count; index++)
            {
                peers[index] = await listener.AcceptTcpClientAsync();
            }

            await Task.WhenAll(connects);
            return (clients, peers);
        }
        finally
        {
            listener.Stop();
        }
    }
}
