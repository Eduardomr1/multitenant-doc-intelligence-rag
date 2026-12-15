using DocIntel.Application.Abstractions;
using DocIntel.Application.Rag;
using DocIntel.Infrastructure.Ingestion;

namespace DocIntel.UnitTests;

public sealed class ContentHasherAndQueueTests
{
    [Fact]
    public void ComputeSha256Hex_NormalizesLineEndingsAndWhitespace()
    {
        string h1 = ContentHasher.ComputeSha256Hex("text/plain", "Line 1\r\nLine 2  ");
        string h2 = ContentHasher.ComputeSha256Hex("TEXT/PLAIN", "  Line 1\nLine 2");
        string h3 = ContentHasher.ComputeSha256Hex("text/markdown", "Line 1\nLine 2");

        Assert.Equal(64, h1.Length);
        Assert.Equal(h1, h2);
        Assert.NotEqual(h1, h3);
    }

    [Fact]
    public async Task ChannelIngestionQueue_PreservesFifoOrderAndPendingCount()
    {
        var queue = new ChannelIngestionQueue(capacity: 8);
        var job1 = new IngestionJob(Guid.NewGuid(), "tenant-alpha", Guid.NewGuid(), "api-key", "di_alpha_ful");
        var job2 = new IngestionJob(Guid.NewGuid(), "tenant-beta", Guid.NewGuid(), "api-key", "di_beta_full");

        await queue.EnqueueAsync(job1);
        await queue.EnqueueAsync(job2);
        Assert.Equal(2, queue.PendingCount);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var dequeued = new List<IngestionJob>();
        await foreach (var item in queue.DequeueAllAsync(cts.Token))
        {
            dequeued.Add(item);
            if (dequeued.Count == 2)
            {
                break;
            }
        }

        Assert.Equal([job1.DocumentId, job2.DocumentId], dequeued.Select(j => j.DocumentId).ToArray());
        Assert.Equal(0, queue.PendingCount);
    }
}
