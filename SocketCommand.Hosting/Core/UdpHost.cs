// --------------------------------------------------------------------------------------------------
// <copyright file="UdpHost.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Core;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SocketCommand.Hosting.Config;
using SocketCommand.Hosting.Defaults;
using SocketCommand.Hosting.Models;
using System.Net;
using System.Net.Sockets;

/// <summary>
/// UDP Host is a background service that listens for incoming UDP packets.
/// </summary>
internal class UdpHost : BackgroundService
{
    private readonly UdpClient udpServer;
    private readonly SocketConfiguration config;
    private readonly DefaultMessageProcessor processor;
    private readonly ILogger<UdpHost> logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="UdpHost"/> class.
    /// </summary>
    /// <param name="config">Socket Configuration.</param>
    /// <param name="sp">Service Provider.</param>
    /// <param name="logger">Logger.</param>
    public UdpHost(IOptions<SocketConfiguration> config, IServiceProvider sp, ILogger<UdpHost> logger)
    {
        this.config = config.Value;
        this.logger = logger;
        this.udpServer = new UdpClient(config.Value.UdpPort, AddressFamily.InterNetwork);
        this.processor = sp.GetRequiredService<DefaultMessageProcessor>();
    }

    /// <summary>
    /// Disposes the UDP server and any other resources.
    /// </summary>
    public override void Dispose()
    {
        udpServer?.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Executes the main loop that will listen to incoming UDP packets.
    /// </summary>
    /// <param name="stoppingToken">Cancellation Token.</param>
    /// <returns>A <see cref="Task"/>.</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            logger.LogInformation("Starting UDP Listener on port: {port}", ((IPEndPoint?)udpServer.Client?.LocalEndPoint)?.Port ?? 0);
            while (!stoppingToken.IsCancellationRequested)
            {
                var remoteEP = await udpServer.ReceiveAsync(stoppingToken);
                await TryRespondAsync(remoteEP, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "UDP discovery listener stopped after an error.");
        }
        finally
        {
            udpServer.Close();
            udpServer.Dispose();
        }
    }

    /// <summary>
    /// Tries to respond to the UDP request.
    /// </summary>
    /// <param name="remoteEP">UDP request peer.</param>
    private async Task TryRespondAsync(UdpReceiveResult remoteEP, CancellationToken cancellationToken)
    {
        try
        {
            logger.LogInformation("Received UDP message from {remoteEndPoint}", remoteEP.RemoteEndPoint.Address.ToString());

            var message = await processor.Deserialize<DiscoveryRequest>(remoteEP.Buffer);
            var response = DiscoveryProtocol.CreateResponse(message, config.UdpSecret, config.Port);
            if (response is not null)
            {
                var responseBuffer = await processor.Serialize(response);
                await udpServer.SendAsync(responseBuffer.AsMemory(), remoteEP.RemoteEndPoint, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error processing UDP message from {remoteEndPoint}", remoteEP.RemoteEndPoint.Address);
        }
    }
}
