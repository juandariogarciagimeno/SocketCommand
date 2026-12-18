namespace SocketCommand.UnitTest;

using System.Buffers.Binary;
using System.IO;
using SocketCommand.Hosting.Core;

[TestFixture]
public class MessageFrameProtocolTest
{
    private const int MaxMessageSize = 64;

    [Test]
    public async Task ReadAsync_handles_fragmented_prefix_and_payload()
    {
        var payload = new byte[] { 10, 20, 30, 40, 50 };
        var stream = new FragmentingMemoryStream(EncodeFrame(payload), maxReadSize: 1);

        var result = await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize);

        Assert.That(result, Is.EqualTo(payload));
    }

    [Test]
    public async Task ReadAsync_reads_consecutive_frames_and_returns_null_at_clean_end()
    {
        var stream = new MemoryStream(EncodeFrame([1, 2]).Concat(EncodeFrame([3, 4, 5])).ToArray());

        Assert.That(await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize), Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize), Is.EqualTo(new byte[] { 3, 4, 5 }));
        Assert.That(await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize), Is.Null);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(65)]
    public void ReadAsync_rejects_invalid_or_oversized_lengths(int length)
    {
        var prefix = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(prefix, length);
        var stream = new MemoryStream(prefix);

        Assert.ThrowsAsync<InvalidDataException>(async () => await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize));
    }

    [Test]
    public void ReadAsync_rejects_truncated_prefix()
    {
        var stream = new MemoryStream([0, 0, 0]);

        Assert.ThrowsAsync<EndOfStreamException>(async () => await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize));
    }

    [Test]
    public void ReadAsync_rejects_truncated_payload()
    {
        var frame = new byte[sizeof(int) + 2];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, sizeof(int)), 4);
        frame[sizeof(int)] = 1;
        frame[sizeof(int) + 1] = 2;
        var stream = new MemoryStream(frame);

        Assert.ThrowsAsync<EndOfStreamException>(async () => await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize));
    }

    [Test]
    public void ReadAsync_throws_if_cancelled()
    {
        var stream = new MemoryStream(EncodeFrame([1]));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.CatchAsync<OperationCanceledException>(async () => await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize, cancellation.Token));
    }

    [TestCaseSource(nameof(InvalidPayloads))]
    public void WriteAsync_rejects_empty_or_oversized_payload(byte[] payload)
    {
        using var stream = new MemoryStream();
        using var writeSemaphore = new SemaphoreSlim(1, 1);

        Assert.ThrowsAsync<InvalidDataException>(async () =>
            await MessageFrameProtocol.WriteAsync(stream, payload, MaxMessageSize, writeSemaphore));
        Assert.That(stream.Length, Is.Zero);
    }

    [Test]
    public async Task WriteAsync_serializes_concurrent_frames_without_interleaving()
    {
        const int messageCount = 32;
        var stream = new SlowRecordingStream();
        using var writeSemaphore = new SemaphoreSlim(1, 1);

        var payloads = Enumerable.Range(1, messageCount)
            .Select(i => BitConverter.GetBytes(i))
            .ToArray();

        await Task.WhenAll(payloads.Select(payload =>
            MessageFrameProtocol.WriteAsync(stream, payload, MaxMessageSize, writeSemaphore)));

        Assert.That(stream.MaximumConcurrentWrites, Is.EqualTo(1));
        stream.Position = 0;
        var received = new List<int>();
        for (var i = 0; i < messageCount; i++)
        {
            var payload = await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize);
            Assert.That(payload, Is.Not.Null);
            received.Add(BitConverter.ToInt32(payload!));
        }

        Assert.That(await MessageFrameProtocol.ReadAsync(stream, MaxMessageSize), Is.Null);
        Assert.That(received, Is.EquivalentTo(Enumerable.Range(1, messageCount)));
    }

    private static IEnumerable<TestCaseData> InvalidPayloads()
    {
        yield return new TestCaseData(Array.Empty<byte>()).SetName("WriteAsync_rejects_empty_payload");
        yield return new TestCaseData(new byte[MaxMessageSize + 1]).SetName("WriteAsync_rejects_oversized_payload");
    }

    private static byte[] EncodeFrame(byte[] payload)
    {
        var frame = new byte[sizeof(int) + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, sizeof(int)), payload.Length);
        payload.CopyTo(frame.AsSpan(sizeof(int)));
        return frame;
    }

    private sealed class FragmentingMemoryStream(byte[] content, int maxReadSize) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(maxReadSize, buffer.Length)], cancellationToken);
        }
    }

    private sealed class SlowRecordingStream : MemoryStream
    {
        private int activeWrites;
        private int maximumConcurrentWrites;

        public int MaximumConcurrentWrites => maximumConcurrentWrites;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var active = Interlocked.Increment(ref activeWrites);
            UpdateMaximum(active);
            try
            {
                await Task.Delay(5, cancellationToken);
                await base.WriteAsync(buffer, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref activeWrites);
            }
        }

        private void UpdateMaximum(int active)
        {
            var current = maximumConcurrentWrites;
            while (active > current)
            {
                var previous = Interlocked.CompareExchange(ref maximumConcurrentWrites, active, current);
                if (previous == current)
                {
                    return;
                }

                current = previous;
            }
        }
    }
}
