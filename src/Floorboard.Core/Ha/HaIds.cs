using System;
using System.Collections.Generic;

namespace Floorboard.Core.Ha
{
    /// <summary>
    /// Stable int ids for HA string keys (area ids, entity ids). The id is a deterministic FNV-1a hash into 100000..1999999999, so it survives restarts
    /// without storage; a collision moves to the next free number (only possible order-dependently, so full loads register keys in sorted order). Two-way.
    /// </summary>
    public sealed class HaIds
    {
        public const int Min = 100000, Range = 1999900000;
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _keys = new Dictionary<int, string>();

        public static int Hash(string key)
        {
            uint h = 2166136261;
            foreach (char c in key) { h ^= (byte)(c & 0xFF); h *= 16777619; h ^= (byte)(c >> 8); h *= 16777619; }
            return Min + (int)(h % (uint)Range);
        }

        public int Get(string key)
        {
            lock (_ids)
            {
                int id; if (_ids.TryGetValue(key, out id)) return id;
                id = Hash(key);
                while (_keys.ContainsKey(id)) id = id >= Min + Range - 1 ? Min : id + 1;
                _ids[key] = id; _keys[id] = key; return id;
            }
        }

        public bool TryKey(int id, out string key) { lock (_ids) return _keys.TryGetValue(id, out key); }
    }
}
