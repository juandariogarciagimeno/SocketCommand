using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting;
using SocketCommand.Abstractions.Attributes;
using SocketCommand.Compression._7Zip;

var builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false, reloadOnChange: false);
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json"), optional: true, reloadOnChange: false);
builder.AddSocketCommand()
    .With7ZipCompression()
    .WithAESEncryption()
    .WithCommand("ping", async (ISocketManager caller) =>
    {
        Console.WriteLine("ping");
        await Task.Delay(250);
        await caller.Send("ping");
    });

var host = builder.Build();

await host.StartAsync();

await Task.Delay(5000);

var connectionManager = host.Services.GetRequiredService<IConnectionManager>();
var discoveries = await connectionManager.Discover();
var found = discoveries.FirstOrDefault();
var targetAddress = found?.Address ?? "127.0.0.1";
var targetPort = found?.Port ?? 5000;
var connection = await connectionManager.ConnectTo(targetAddress, targetPort);
if (connection is null)
{
    throw new InvalidOperationException("Could not connect to the Console example peer.");
}

var testObj = new TestObject() { Id = 3, Name = "Test" };
await connection.Send("testdata", testObj);

await connectionManager.CloseConnection(connection);

await Task.Delay(5000);

connection = await connectionManager.ConnectTo(targetAddress, targetPort);
if (connection is null)
{
    throw new InvalidOperationException("Could not reconnect to the Console example peer.");
}
await connection.Send<object>("ping");

if (args.Contains("--continuous-ping", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine("Starting continuous ping. Press Ctrl+C to stop.");
    var stoppingToken = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
    try
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await connection.Send("ping");
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
    {
    }
}

await host.WaitForShutdownAsync();

[SocketMessage]
public class TestObject
{
    [Order(1)]
    public int Id { get; set; }

    [Order(2)]
    public string Name { get; set; }
}
