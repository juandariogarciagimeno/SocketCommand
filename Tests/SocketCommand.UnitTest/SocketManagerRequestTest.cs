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
    public async Task Concurrent_requests_are_correlated_to_their_responses_out_of_order()
    {
        const int requestCount = 8;
        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var serviceProvider = CreateServiceProvider())
        using (var socketManager = CreateSocketManager(client, serviceProvider, timeout: 5000))
        {
            var serializer = new DefaultSocketMessageSerializer();
            var requests = Enumerable.Range(0, requestCount)
                .Select(requestId => socketManager.Send<DecoratedObject, DecoratedObject>("request", CreateResponse(requestId)))
                .ToArray();

            var receivedRequests = new List<(Guid CorrelationId, int RequestValue)>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            for (var requestIndex = 0; requestIndex < requestCount; requestIndex++)
            {
                var frame = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, timeout.Token);
                Assert.That(frame, Is.Not.Null);
                var parsedRequest = SocketMessageHeader.Parse(frame!);
                var requestBody = (DecoratedObject)serializer.Deserialize(parsedRequest.Body, typeof(DecoratedObject))!;
                receivedRequests.Add((parsedRequest.CorrelationId, requestBody.IntValue));
            }

            Assert.That(receivedRequests.Select(request => request.CorrelationId).Distinct().Count(), Is.EqualTo(requestCount));
            foreach (var request in receivedRequests.AsEnumerable().Reverse())
            {
                var response = CreateMessage("request", request.CorrelationId, CreateResponse(request.RequestValue + 100), serializer);
                await socketManager.HandleMessageAsync(response);
            }

            var results = await Task.WhenAll(requests);

            Assert.That(results, Has.All.Not.Null);
            Assert.That(results.Select(result => result!.IntValue), Is.EquivalentTo(Enumerable.Range(100, requestCount)));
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
            var timedOutFrame = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, timeout.Token);
            var nextRequestFrame = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, timeout.Token);
            Assert.That(timedOutFrame, Is.Not.Null);
            Assert.That(nextRequestFrame, Is.Not.Null);
            var timedOutId = SocketMessageHeader.Parse(timedOutFrame!).CorrelationId;
            var nextRequestId = SocketMessageHeader.Parse(nextRequestFrame!).CorrelationId;
            Assert.That(timedOutId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(nextRequestId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(nextRequestId, Is.Not.EqualTo(timedOutId));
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

    private static byte[] CreateMessage(string command, Guid correlationId, DecoratedObject response, ISocketMessageSerializer serializer)
    {
        var commandBytes = Encoding.ASCII.GetBytes(command);
        var body = serializer.Serialize(response);
        var message = new byte[33 + body.Length];
        commandBytes.CopyTo(message, 0);
        SocketMessageHeader.Encode(command, correlationId, isResponse: true).CopyTo(message, 0);
        body.CopyTo(message, 33);
        return message;
    }
}
