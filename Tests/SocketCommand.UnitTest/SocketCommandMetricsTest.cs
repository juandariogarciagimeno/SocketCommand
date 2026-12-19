namespace SocketCommand.UnitTest;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Core;
using SocketCommand.Hosting.Defaults;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;

[TestFixture]
public class SocketCommandMetricsTest
{
    [Test]
    public async Task Connection_lifecycle_updates_started_closed_and_active_metrics()
    {
        long started = 0;
        long closed = 0;
        long framesSent = 0;
        long active = -1;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "SocketCommand")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "socketcommand.connections.started")
            {
                Interlocked.Add(ref started, measurement);
            }
            else if (instrument.Name == "socketcommand.connections.closed")
            {
                Interlocked.Add(ref closed, measurement);
            }
            else if (instrument.Name == "socketcommand.frames.sent")
            {
                Interlocked.Add(ref framesSent, measurement);
            }
            else if (instrument.Name == "socketcommand.connections.active")
            {
                Interlocked.Exchange(ref active, measurement);
            }
        });
        listener.Start();

        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var provider = CreateServiceProvider())
        {
            var manager = (ConnectionManager)provider.GetRequiredService<IConnectionManager>();
            var socket = manager.BeginSocket(client);
            listener.RecordObservableInstruments();
            Assert.That(active, Is.EqualTo(1));

            await socket.Send("metric-probe");
            using (var sendTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
            {
                Assert.That(await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, sendTimeout.Token), Is.Not.Null);
            }

            await manager.CloseConnection(socket);
            listener.RecordObservableInstruments();

            Assert.That(started, Is.EqualTo(1));
            Assert.That(closed, Is.EqualTo(1));
            Assert.That(framesSent, Is.GreaterThanOrEqualTo(1));
            Assert.That(active, Is.Zero);
        }
    }

    private static ServiceProvider CreateServiceProvider()
    {
        var configuration = new SocketConfiguration { MaxMessageSize = 1024, KeepAlivePeriod = 60_000 };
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
