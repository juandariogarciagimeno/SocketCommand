// --------------------------------------------------------------------------------------------------
// <copyright file="SocketManager.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using Microsoft.Extensions.DependencyInjection;
using System.Linq.Expressions;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Diagnostics.CodeAnalysis;
using SocketCommand.Hosting.Defaults;
using System.Collections.Generic;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SocketCommand.Hosting.Models;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting.Config;

/// <summary>
/// SocketManager is a class that manages the socket connection and message processing.
/// </summary>
[SuppressMessage("Reliability", "CA2213:Disposable fields should be disposed", Justification = "The write gate may still be unwinding cancellation when the socket is disposed; disposing it here would race active WaitAsync/Release calls.")]
public sealed class SocketManager : ISocketManager, IDisposable
{
    private readonly TcpClient socket;
    private readonly Stream stream;
    private readonly int bufferSize = 1024;
    private readonly int maxMessageSize;
    private readonly int timeout = 5000;

    private readonly IServiceProvider serviceProvider;
    private readonly DefaultMessageProcessor processor;
    private readonly ISocketMessageSerializer serializer;
    private readonly IConnectionManager connectionManager;
    private readonly ConcurrentDictionary<Guid, Action<byte[]>> pendingRequests = new();
    private readonly AsyncLocal<Guid> currentRequestId = new();
    private readonly SemaphoreSlim writeSemaphore = new(1, 1);
    private readonly CancellationToken connectionCancellationToken;
    private readonly ILogger<ISocketManager> logger;

    private readonly IEnumerable<Command> handlers;
    private readonly IList<Command> internalHandlers = [];

    private readonly Guid id;

    private readonly int keepAlivePeriod = 30000;
    private readonly int keepAliveThreshold = 10;
    private int keepAliveFailedCount = 0;
    private Timer _keepAliveTimer;

    /// <summary>
    /// Initializes a new instance of the <see cref="SocketManager"/> class.
    /// </summary>
    /// <param name="socket">TCP Socket Connection.</param>
    /// <param name="serviceProvider">Service Provider.</param>
    /// <param name="id">Id of the connection.</param>
    /// <param name="config">Socket Configuration.</param>
    /// <param name="connectionCancellationToken">Token used to cancel connection operations.</param>
    public SocketManager(TcpClient socket, IServiceProvider serviceProvider, Guid id, SocketConfiguration config, CancellationToken connectionCancellationToken = default)
        : this(socket, serviceProvider, id, config, connectionCancellationToken, socket.GetStream())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SocketManager"/> class over a supplied transport stream.
    /// </summary>
    /// <param name="socket">TCP Socket Connection.</param>
    /// <param name="serviceProvider">Service Provider.</param>
    /// <param name="id">Id of the connection.</param>
    /// <param name="config">Socket Configuration.</param>
    /// <param name="connectionCancellationToken">Connection cancellation token.</param>
    /// <param name="transportStream">Plain or TLS protected stream to use for communication.</param>
    internal SocketManager(TcpClient socket, IServiceProvider serviceProvider, Guid id, SocketConfiguration config, CancellationToken connectionCancellationToken, Stream transportStream)
    {
        this.socket = socket;
        this.stream = transportStream;
        this.id = id;
        this.connectionCancellationToken = connectionCancellationToken;
        this.bufferSize = config.BufferSize;
        this.maxMessageSize = config.MaxMessageSize;
        this.timeout = config.Timeout;
        this.keepAliveThreshold = config.KeepAliveThreshold;
        this.keepAlivePeriod = config.KeepAlivePeriod;
        this.serviceProvider = serviceProvider;
        this.connectionManager = serviceProvider.GetRequiredService<IConnectionManager>();
        this.processor = serviceProvider.GetRequiredService<DefaultMessageProcessor>();
        this.serializer = serviceProvider.GetRequiredService<ISocketMessageSerializer>();
        this.handlers = serviceProvider.GetServices<Command>();
        this.logger = serviceProvider.GetRequiredService<ILogger<ISocketManager>>();

        this.internalHandlers =
        [
            new Command()
            {
                Name = "disconnect",
                Handler = (Func<Task>)(() => connectionManager.CloseConnection(this)),
            },
            new Command()
            {
                Name = "keepalive",
                Handler = () =>
                {
                    Interlocked.Exchange(ref keepAliveFailedCount, 0);
                },
            },
        ];
    }

    /// <summary>
    /// Gets the connection Id.
    /// </summary>
    public Guid Id => id;

    /// <summary>
    /// Disposes the instance properties and finishes the connection.
    /// </summary>
    public void Dispose()
    {
        _keepAliveTimer?.Dispose();
        stream?.Dispose();
        socket?.Close();
        socket?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Asynchronously send a message to the connected peer.
    /// </summary>
    /// <typeparam name="T">Type of the content to send.</typeparam>
    /// <param name="command">Command name to invoke.</param>
    /// <param name="data">Param data to be sent to the socket.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    public async Task Send<T>(string command, T data)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(data);

            byte[] header = ComputeHeader(command, correlationId: currentRequestId.Value, isResponse: currentRequestId.Value != Guid.Empty);

            var serializedData = serializer.Serialize(data);
            serializedData = header.Concat(serializedData).ToArray();

            serializedData = await processor.CompressAndEncrypt(serializedData);

            await SendPacketAsync(serializedData);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error sending data to the connected peer.");
        }
    }

    /// <summary>
    /// Asynchronously sends a bodyless message to the connected peer.
    /// </summary>
    /// <param name="command">Command name to invoke.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    public async Task Send(string command)
    {
        byte[] serializedData = await processor.CompressAndEncrypt(ComputeHeader(command, correlationId: currentRequestId.Value, isResponse: currentRequestId.Value != Guid.Empty));

        await SendPacketAsync(serializedData);
    }

    /// <summary>
    /// Synchronously sends a bodyless message to the connected peer and waits for the peer to respond. the default timeout is 5 seconds, configurable through app config.
    /// </summary>
    /// <typeparam name="TRes">Expected response type.</typeparam>
    /// <param name="command">Command name to invoke.</param>
    /// <returns>The response from the command.</returns>
    public async Task<TRes?> Send<TRes>(string command)
    {
        return await SendAndWaitAsync<TRes>(command, (correlationId, token) => SendCorrelatedAsync(command, null, correlationId, token));
    }

    /// <summary>
    /// synchronously sends a message to the connected peer and waits for the peer to respond. the default timeout is 5 seconds, configurable through app config.
    /// </summary>
    /// <typeparam name="TReq">Request type.</typeparam>
    /// <typeparam name="TRes">Expected response type.</typeparam>
    /// <param name="command">Command name to invoke.</param>
    /// <param name="data">Request data.</param>
    /// <returns>The response from the command.</returns>
    public async Task<TRes?> Send<TReq, TRes>(string command, TReq data)
    {
        return await SendAndWaitAsync<TRes>(command, (correlationId, token) => SendCorrelatedAsync(command, data, correlationId, token));
    }

    /// <summary>
    /// Asynchronously receives a message from the connected peer.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The received data.</returns>
    public async Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var frame = await MessageFrameProtocol.ReadAsync(stream, maxMessageSize, cancellationToken);
            if (frame is not null)
            {
                SocketCommandMetrics.FrameReceived();
            }

            return frame;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error receiving data from the connected peer.");
            return null;
        }
    }

    private async Task<TRes?> SendAndWaitAsync<TRes>(string command, Func<Guid, CancellationToken, Task> send)
    {
        using var timeoutCancellation = new CancellationTokenSource(timeout);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(timeoutCancellation.Token, connectionCancellationToken);
        var correlationId = Guid.NewGuid();
        var response = new TaskCompletionSource<TRes?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<byte[]> responseHandler = body =>
        {
            try
            {
                response.TrySetResult(body.Length > 0 ? (TRes?)serializer.Deserialize(body, typeof(TRes)) : default);
            }
            catch (Exception exception)
            {
                response.TrySetException(exception);
            }
        };

        try
        {
            if (!pendingRequests.TryAdd(correlationId, responseHandler))
            {
                throw new InvalidOperationException("Could not register the request correlation id.");
            }

            await send(correlationId, linkedCancellation.Token);
            return await response.Task.WaitAsync(linkedCancellation.Token);
        }
        catch (OperationCanceledException) when (timeoutCancellation.IsCancellationRequested || connectionCancellationToken.IsCancellationRequested)
        {
            if (timeoutCancellation.IsCancellationRequested)
            {
                logger.LogWarning("Timeout waiting for response to {Command}", command);
            }

            return default;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error sending data to the connected peer.");
            return default;
        }
        finally
        {
            pendingRequests.TryRemove(correlationId, out _);
        }
    }

    private async Task SendCorrelatedAsync(string command, object? data, Guid correlationId, CancellationToken cancellationToken)
    {
        byte[] message = ComputeHeader(command, correlationId: correlationId);
        if (data is not null)
        {
            message = message.Concat(serializer.Serialize(data)).ToArray();
        }

        message = await processor.CompressAndEncrypt(message);
        await SendPacketAsync(message, cancellationToken);
    }

    /// <summary>
    /// Sends an internal message to the connected peer.
    /// </summary>
    /// <param name="command">Command name to invoke.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    internal async Task SendInternal(string command, CancellationToken cancellationToken = default)
    {
        byte[] serializedData = await processor.CompressAndEncrypt(ComputeHeader(command, true));

        await SendPacketAsync(serializedData, cancellationToken);
    }

    /// <summary>
    /// Starts the loop that will listen for incomming messages and invoke commands.
    /// </summary>
    /// <param name="token">Cancellation Token.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    internal async Task Start(CancellationToken token = default)
    {
        BeginKeepAlive(token);
        await MainLoop(token);
    }

    private async Task SendPacketAsync(byte[] packet, CancellationToken cancellationToken = default)
    {
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(connectionCancellationToken, cancellationToken);
        await MessageFrameProtocol.WriteAsync(stream, packet, maxMessageSize, writeSemaphore, linkedCancellation.Token);
        SocketCommandMetrics.FrameSent();
    }

    private async Task MainLoop(CancellationToken token = default)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var data = await ReceiveAsync(token);
                if (data == null)
                {
                    break;
                }

                data = await processor.DecryptAndDecompress(data);

                if (data == null)
                {
                    continue;
                }

                await HandleMessageAsync(data);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error processing a message from the connected peer.");
            }
        }
    }

    private void BeginKeepAlive(CancellationToken token = default)
    {
        _keepAliveTimer = new Timer(
            state =>
            {
                _ = Task.Run(
                    async () =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        try
                        {
                            if (Interlocked.Increment(ref keepAliveFailedCount) > keepAliveThreshold)
                            {
                                logger.LogWarning("Keepalive failed too many times, disconnecting.");
                                await connectionManager.CloseConnection(this);
                                _keepAliveTimer?.Dispose();
                                return;
                            }

                            await SendInternal("keepalive");
                        }
                        catch (Exception ex)
                        {
                            logger.LogError(ex, "Error sending keepalive message.");
                        }
                    });
            },
            null,
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(keepAlivePeriod));
    }

    /// <summary>
    /// Handles the received message and if its a valid command will invoke it.
    /// </summary>
    /// <param name="data">received data.</param>
    internal async Task HandleMessageAsync(byte[] data)
    {
        var (commandName, correlationId, body, isInternal, isResponse) = ParseHeader(data);

        if (isResponse)
        {
            if (correlationId != Guid.Empty && pendingRequests.TryRemove(correlationId, out var pendingRequest))
            {
                pendingRequest(body);
            }

            return;
        }

        Command? handler = null;
        if (isInternal)
        {
            handler = internalHandlers.FirstOrDefault(x => x.Name == commandName);
        }
        else
        {
            handler = handlers.FirstOrDefault(x => x.Name == commandName);
        }

        if (handler != null)
        {
            using var scope = serviceProvider.CreateScope();
            var commandParameterType = handler.Parameters.FirstOrDefault()?.ParameterType;
            var parameters = body.Length > 0 && commandParameterType != null ? serializer.Deserialize(body, commandParameterType) : default;
            List<object> arguments = new List<object>();
            foreach (var p in handler.Parameters)
            {
                if (parameters is not null && p.ParameterType.IsInstanceOfType(parameters))
                {
                    arguments.Add(parameters);
                    continue;
                }

                if (p.ParameterType.IsInstanceOfType(this))
                {
                    arguments.Add(this);
                    continue;
                }

                var service = scope.ServiceProvider.GetService(p.ParameterType);
                if (service != null)
                {
                    arguments.Add(service);
                    continue;
                }

                throw new InvalidOperationException($"Unable to resolve command parameter '{p.Name}' of type '{p.ParameterType}'.");
            }

            var previousRequestId = currentRequestId.Value;
            currentRequestId.Value = correlationId;
            object? result;
            try
            {
                result = handler.Invoke([.. arguments]);
            }
            finally
            {
                currentRequestId.Value = previousRequestId;
            }

            if (result is Task task)
            {
                await task;
            }
            else if (result is ValueTask valueTask)
            {
                await valueTask;
            }
            else if (result is not null &&
                result.GetType().IsGenericType &&
                result.GetType().GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                var asTask = result.GetType().GetMethod(nameof(ValueTask<int>.AsTask))?.Invoke(result, null) as Task;
                if (asTask is not null)
                {
                    await asTask;
                }
            }
        }
    }

    /// <summary>
    /// Computes the message header.
    /// </summary>
    /// <param name="command">Command Name.</param>
    /// <param name="isinternal">Whether the command is internal or user-made.</param>
    /// <returns>the codified byte array.</returns>
    private byte[] ComputeHeader(string command, bool isinternal = false, Guid correlationId = default, bool isResponse = false)
    {
        return SocketMessageHeader.Encode(command, correlationId, isinternal, isResponse);
    }

    /// <summary>
    /// Parses the header of the message.
    /// </summary>
    /// <param name="header">header data.</param>
    /// <returns>A tuple of data contained in the header. The command Name, the Id of the peer connection, the body of the messasge and whether the command is internal.</returns>
    private (string command, Guid correlationId, byte[] body, bool isInternal, bool isResponse) ParseHeader(byte[] header)
    {
        return SocketMessageHeader.Parse(header);
    }

    /// <summary>
    /// Creates a caster for the given type.
    /// </summary>
    /// <param name="targetType">Dynamic type.</param>
    /// <returns>A func for casting types.</returns>
    private static Func<object, object> CreateCaster(Type targetType)
    {
        var param = Expression.Parameter(typeof(object), "input");
        var converted = Expression.Convert(Expression.Convert(param, targetType), typeof(object));
        var lambda = Expression.Lambda<Func<object, object>>(converted, param);
        return lambda.Compile();
    }
}
