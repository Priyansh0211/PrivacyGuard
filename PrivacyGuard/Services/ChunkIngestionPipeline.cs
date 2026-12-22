using System.Threading.Channels;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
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
