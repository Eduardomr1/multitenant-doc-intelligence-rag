using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DocIntel.Application.Abstractions;

namespace DocIntel.Infrastructure.Ingestion;

public sealed class ChannelIngestionQueue : IIngestionQueue
{
    private readonly Channel<IngestionJob> _channel;
    private int _pendingCount;

    public ChannelIngestionQueue(int capacity = 256)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        };
        _channel = Channel.CreateBounded<IngestionJob>(options);
    }

    public int PendingCount => Volatile.Read(ref _pendingCount);

    public async ValueTask EnqueueAsync(IngestionJob job, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _pendingCount);
        try
        {
            await _channel.Writer.WriteAsync(job, cancellationToken);
        }
        catch
        {
            Interlocked.Decrement(ref _pendingCount);
            throw;
        }
    }

    public async IAsyncEnumerable<IngestionJob> DequeueAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var job in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            Interlocked.Decrement(ref _pendingCount);
            yield return job;
        }
    }
}
