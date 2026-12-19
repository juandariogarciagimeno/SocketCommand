namespace SocketCommand.Hosting.Core;

using System.Diagnostics.Metrics;

/// <summary>
/// Low-cardinality transport metrics for OpenTelemetry and other .NET metric listeners.
/// </summary>
internal static class SocketCommandMetrics
{
    private static readonly Meter Meter = new("SocketCommand");
    private static readonly Counter<long> ConnectionsStarted = Meter.CreateCounter<long>("socketcommand.connections.started");
    private static readonly Counter<long> ConnectionsClosed = Meter.CreateCounter<long>("socketcommand.connections.closed");
    private static readonly Counter<long> FramesSent = Meter.CreateCounter<long>("socketcommand.frames.sent", "{frame}");
    private static readonly Counter<long> FramesReceived = Meter.CreateCounter<long>("socketcommand.frames.received", "{frame}");
    private static readonly ObservableGauge<long> ActiveConnectionsGauge = Meter.CreateObservableGauge(
        "socketcommand.connections.active",
        () => Interlocked.Read(ref activeConnections),
        "{connection}");
    private static long activeConnections;

    internal static void ConnectionStarted()
    {
        Interlocked.Increment(ref activeConnections);
        ConnectionsStarted.Add(1);
    }

    internal static void ConnectionClosed()
    {
        Interlocked.Decrement(ref activeConnections);
        ConnectionsClosed.Add(1);
    }

    internal static void FrameSent() => FramesSent.Add(1);

    internal static void FrameReceived() => FramesReceived.Add(1);
}
