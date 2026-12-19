using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using SocketCommand.Abstractions.Interfaces;
using SocketCommand.Hosting;
using SocketCommand.Abstractions.Attributes;
using SocketCommand.Compression._7Zip;

var builder = Host.CreateDefaultBuilder(args)
    .ConfigureAppConfiguration((_, configuration) =>
    {
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false, reloadOnChange: false);
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json"), optional: true, reloadOnChange: false);
    });
builder.AddSocketCommand((sb) =>
{
    sb
    .WithAESEncryption()
    .With7ZipCompression()
    .WithUdpDiscovery()
    .WithCommand("ping", async (ISocketManager caller) =>
    {
        Console.WriteLine("ping");
        await Task.Delay(250);
        await caller.Send("ping");
    })
    .WithCommand("testdata", async (TestObject o) =>
    {
        Console.WriteLine($"Id = {o.Id}, Name = {o.Name}");
    });
});

var host = builder.Build();

await host.StartAsync();
await host.WaitForShutdownAsync();


[SocketMessage]
public class TestObject
{
    [Order(1)]
    public int Id { get; set; }

    [Order(2)]
    public string Name { get; set; }
}
