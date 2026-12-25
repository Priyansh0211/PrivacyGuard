using System.Threading.Channels;
using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// Entry point for both channels (Direct DB, Webhook). Holds the bounded RAM buffer.
    /// </summary>
    public interface IChunkIngestionPipeline
    {
        /// <summary>
        /// Puts a chunk in the RAM channel. Waits (no thread blocked) while the channel is full: this is the backpressure.
        /// Await <see cref="IngestionChunk.PersistedTask"/> to know when the rows are durable on disk.
        /// </summary>
        ValueTask EnqueueChunkAsync(IngestionChunk chunk, CancellationToken cancellationToken = default);

        ChannelReader<IngestionChunk> Reader { get; }

        int BufferedChunks { get; }
    }
}
