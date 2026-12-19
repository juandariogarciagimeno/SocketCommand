namespace SocketCommand.UnitTest;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SocketCommand.Hosting.Core;

[TestFixture]
public class SocketHostBuilderHandlerTest
{
    [Test]
    public void WithCommand_rejects_invalid_command_names_during_registration()
    {
        var builder = CreateBuilder();

        Assert.Throws<ArgumentException>(() => builder.WithCommand("invalid\ncommand", (Action)(() => { })));
    }

    [Test]
    public void WithCommand_rejects_by_reference_handler_parameters_during_registration()
    {
        var builder = CreateBuilder();

        Assert.Throws<ArgumentException>(() => builder.WithCommand("ref-command", (RefHandler)Mutate));
    }

    private static SocketHostBuilder CreateBuilder()
    {
        return new SocketHostBuilder(new ServiceCollection(), new ConfigurationBuilder().Build());
    }

    private static void Mutate(ref int value)
    {
        value++;
    }

    private delegate void RefHandler(ref int value);
}
