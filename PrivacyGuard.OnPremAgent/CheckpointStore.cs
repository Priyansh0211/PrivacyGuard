using System.Text.Json;

namespace PrivacyGuard.OnPremAgent
{
    public sealed class AgentState
    {
        /// <summary>Highest key that Kavach has acknowledged (HTTP 202). The next read starts after it.</summary>
        public long LastSyncedId { get; set; }

        /// <summary>The Kavach job of the load that is in progress (null between loads).</summary>
        public Guid? JobId { get; set; }
    }

    /// <summary>checkpoint.json, written atomically (temp file + replace) so a power cut never leaves half a file.</summary>
    public sealed class CheckpointStore
    {
        private readonly string _path;

        public CheckpointStore(string path) => _path = Path.GetFullPath(path);

        public AgentState Load()
        {
            if (!File.Exists(_path)) return new AgentState();
            var state = JsonSerializer.Deserialize<AgentState>(File.ReadAllText(_path));
            return state ?? new AgentState();
        }

        public void Save(AgentState state)
        {
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state));
            File.Move(temp, _path, overwrite: true);
        }
    }
}
