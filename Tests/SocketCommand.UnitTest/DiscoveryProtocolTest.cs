namespace SocketCommand.UnitTest;

using SocketCommand.Hosting.Core;
using SocketCommand.Hosting.Models;

[TestFixture]
public class DiscoveryProtocolTest
{
    [Test]
    public void CreateResponse_returns_tcp_port_for_matching_secret()
    {
        var request = new DiscoveryRequest { SecretKey = "shared-secret" };

        var response = DiscoveryProtocol.CreateResponse(request, "shared-secret", 5050);

        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TcpPort, Is.EqualTo(5050));
    }

    [TestCase("wrong-secret")]
    [TestCase("")]
    public void CreateResponse_rejects_nonmatching_secret(string suppliedSecret)
    {
        var request = new DiscoveryRequest { SecretKey = suppliedSecret };

        var response = DiscoveryProtocol.CreateResponse(request, "shared-secret", 5050);

        Assert.That(response, Is.Null);
    }

    [Test]
    public void CreateResponse_rejects_null_request_or_missing_configured_secret()
    {
        Assert.That(DiscoveryProtocol.CreateResponse(null, "shared-secret", 5050), Is.Null);
        Assert.That(DiscoveryProtocol.CreateResponse(new DiscoveryRequest { SecretKey = "shared-secret" }, null, 5050), Is.Null);
    }
}
