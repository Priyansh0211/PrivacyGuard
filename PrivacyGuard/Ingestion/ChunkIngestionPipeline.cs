using System.Threading.Channels;

namespace PrivacyGuard.Ingestion
{
    /// <summary>
    /// Entry point for all three channels (Direct DB, Webhook, On-Prem Agent). Holds the bounded RAM buffer.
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

    public sealed class ChunkIngestionPipeline : IChunkIngestionPipeline
    {
        private readonly Channel<IngestionChunk> _ramChannel;
        private readonly IngestionRuntime _runtime;

        public ChunkIngestionPipeline(IngestionRuntime runtime)
        {
            _runtime = runtime;
            _ramChannel = Channel.CreateBounded<IngestionChunk>(new BoundedChannelOptions(Math.Max(1, runtime.Options.ChannelCapacity))
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
        }

        public ChannelReader<IngestionChunk> Reader => _ramChannel.Reader;

        public int BufferedChunks => _ramChannel.Reader.Count;

        public ValueTask EnqueueChunkAsync(IngestionChunk chunk, CancellationToken cancellationToken = default)
        {
            _runtime.EnsureReady();
            if (chunk.Rows.Count == 0)
                throw new ArgumentException("A chunk must contain at least one row.", nameof(chunk));
            return _ramChannel.Writer.WriteAsync(chunk, cancellationToken);
        }
    }
}
