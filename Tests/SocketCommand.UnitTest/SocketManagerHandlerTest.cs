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
using System.Net.Sockets;
using System.Text;

[TestFixture]
public class SocketManagerHandlerTest
{
    [Test]
    public async Task HandleMessageAsync_awaits_handler_before_disposing_scope()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScopeProbe? observedScope = null;
        var scopeAliveAfterAwait = false;
        var command = new Command
        {
            Name = "async-command",
            Handler = new Func<DecoratedObject, ScopeProbe, Task>(async (_, scope) =>
            {
                observedScope = scope;
                started.TrySetResult();
                await release.Task;
                scopeAliveAfterAwait = !scope.IsDisposed;
            }),
        };

        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var provider = CreateServiceProvider(command))
        using (var socketManager = CreateSocketManager(client, provider))
        {
            var message = CreateMessage("async-command");
            var handling = socketManager.HandleMessageAsync(message);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.That(handling.IsCompleted, Is.False);
            Assert.That(observedScope!.IsDisposed, Is.False);

            release.TrySetResult();
            await handling.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.That(scopeAliveAfterAwait, Is.True);
            Assert.That(observedScope.IsDisposed, Is.True);
        }
    }

    [Test]
    public async Task HandleMessageAsync_propagates_async_handler_exceptions()
    {
        var command = new Command
        {
            Name = "failing-command",
            Handler = new Func<DecoratedObject, Task>(_ => Task.FromException(new InvalidOperationException("handler failed"))),
        };

        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var provider = CreateServiceProvider(command))
        using (var socketManager = CreateSocketManager(client, provider))
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await socketManager.HandleMessageAsync(CreateMessage("failing-command")));
        }
    }

    [Test]
    public async Task HandleMessageAsync_awaits_generic_value_task_handlers()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new Command
        {
            Name = "value-task",
            Handler = new Func<DecoratedObject, ValueTask<int>>(async _ =>
            {
                started.TrySetResult();
                await release.Task;
                return 42;
            }),
        };

        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var provider = CreateServiceProvider(command))
        using (var socketManager = CreateSocketManager(client, provider))
        {
            var handling = socketManager.HandleMessageAsync(CreateMessage("value-task"));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.That(handling.IsCompleted, Is.False);
            release.TrySetResult();
            await handling.WaitAsync(TimeSpan.FromSeconds(2));
        }
    }

    [Test]
    public async Task Handler_response_inherits_incoming_correlation_id()
    {
        var command = new Command
        {
            Name = "ask",
            Handler = new Func<ISocketManager, Task>(caller => caller.Send("reply")),
        };

        var (client, peer) = await CreateConnectedClientsAsync();
        using (client)
        using (peer)
        using (var provider = CreateServiceProvider(command))
        using (var socketManager = CreateSocketManager(client, provider))
        {
            var requestId = Guid.NewGuid();
            await socketManager.HandleMessageAsync(SocketMessageHeader.Encode("ask", requestId));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var response = await MessageFrameProtocol.ReadAsync(peer.GetStream(), 1024, timeout.Token);
            Assert.That(response, Is.Not.Null);

            var parsedResponse = SocketMessageHeader.Parse(response!);
            Assert.That(parsedResponse.Command, Is.EqualTo("reply"));
            Assert.That(parsedResponse.CorrelationId, Is.EqualTo(requestId));
            Assert.That(parsedResponse.IsResponse, Is.True);
        }
    }

    private static ServiceProvider CreateServiceProvider(Command command)
    {
        return new ServiceCollection()
            .AddLogging()
            .AddScoped<ScopeProbe>()
            .AddSingleton<ISocketMessageSerializer, DefaultSocketMessageSerializer>()
            .AddSingleton<DefaultMessageProcessor>()
            .AddSingleton(Mock.Of<IConnectionManager>())
            .AddSingleton(command)
            .BuildServiceProvider();
    }

    private static SocketManager CreateSocketManager(TcpClient client, IServiceProvider serviceProvider)
    {
        return new SocketManager(client, serviceProvider, Guid.NewGuid(), new SocketConfiguration { MaxMessageSize = 1024 });
    }

    private static byte[] CreateMessage(string command)
    {
        var commandBytes = Encoding.ASCII.GetBytes(command);
        var body = new DefaultSocketMessageSerializer().Serialize(DecoratedObject.Example);
        var message = new byte[33 + body.Length];
        commandBytes.CopyTo(message, 0);
        Guid.NewGuid().ToByteArray().CopyTo(message, 16);
        message[32] = 0x02;
        body.CopyTo(message, 33);
        return message;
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

    private sealed class ScopeProbe : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
