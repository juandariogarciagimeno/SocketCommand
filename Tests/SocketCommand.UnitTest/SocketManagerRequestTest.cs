namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Core;
using SocketCommand.Hosting.Defaults;
using SocketCommand.UnitTest.Models;
using System.Net;
using System.Net.Sockets;
using System.Text;

[TestFixture]
public class SocketManagerRequestTest
{
    [Test]
    public async Task Concurrent_requests_are_sent_one_at_a_time_and_receive_distinct_responses()
    {
        const int requestCount = 8;
        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var serviceProvider = CreateServiceProvider())
        using (var socketManager = CreateSocketManager(client, serviceProvider, timeout: 5000))
        {
            var serializer = new DefaultSocketMessageSerializer();
            var responses = Task.Run(async () =>
            {
                for (var responseId = 1; responseId <= requestCount; responseId++)
                {
                    var request = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024);
                    Assert.That(request, Is.Not.Null);

                    var response = CreateMessage("request", CreateResponse(responseId), serializer);
                    await socketManager.HandleMessageAsync(response);
                }
            });

            var requests = Enumerable.Range(0, requestCount)
                .Select(_ => socketManager.Send<DecoratedObject>("request"))
                .ToArray();
            var results = await Task.WhenAll(requests);
            await responses;

            Assert.That(results, Has.All.Not.Null);
            Assert.That(results.Select(result => result!.IntValue), Is.EquivalentTo(Enumerable.Range(1, requestCount)));
        }
    }

    [Test]
    public async Task Request_timeout_releases_the_single_request_slot()
    {
        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var serviceProvider = CreateServiceProvider())
        using (var socketManager = CreateSocketManager(client, serviceProvider, timeout: 100))
        {
            var result = await socketManager.Send<DecoratedObject>("no-response");

            Assert.That(result, Is.Null);

            var nextRequest = socketManager.Send<DecoratedObject>("next-request");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var firstFrame = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, timeout.Token);
            var secondFrame = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, timeout.Token);
            Assert.That(firstFrame, Is.Not.Null);
            Assert.That(secondFrame, Is.Not.Null);
            await nextRequest;
        }
    }

    private static ServiceProvider CreateServiceProvider()
    {
        return new ServiceCollection()
            .AddLogging()
            .AddSingleton<ISocketMessageSerializer, DefaultSocketMessageSerializer>()
            .AddSingleton<DefaultMessageProcessor>()
            .AddSingleton(Mock.Of<IConnectionManager>())
            .BuildServiceProvider();
    }

    private static SocketManager CreateSocketManager(TcpClient client, IServiceProvider serviceProvider, int timeout)
    {
        var configuration = new SocketConfiguration
        {
            Timeout = timeout,
            MaxMessageSize = 1024,
        };

        return new SocketManager(client, serviceProvider, Guid.NewGuid(), configuration);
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

    private static DecoratedObject CreateResponse(int id)
    {
        return new DecoratedObject
        {
            IntValue = id,
            LongValue = id,
            ShortValue = (short)id,
            ByteValue = (byte)id,
            BoolValue = true,
            FloatValue = id,
            DoubleValue = id,
            StringValue = $"response-{id}",
            Status = TestStatus.Completed,
            Nested = new TestNestedObject { Description = $"nested-{id}", IsValid = true },
        };
    }

    private static byte[] CreateMessage(string command, DecoratedObject response, ISocketMessageSerializer serializer)
    {
        var commandBytes = Encoding.ASCII.GetBytes(command);
        var body = serializer.Serialize(response);
        var message = new byte[33 + body.Length];
        commandBytes.CopyTo(message, 0);
        Guid.NewGuid().ToByteArray().CopyTo(message, 16);
        message[32] = 0x02;
        body.CopyTo(message, 33);
        return message;
    }
}
