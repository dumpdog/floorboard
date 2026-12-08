using System;
using System.Collections.Generic;
using System.Text;

namespace Floorboard.Core.Bus
{
    /// <summary>Frame layer of the state bus: HP1|msgId|part|parts|chunk (STATE-BUS.md).</summary>
    public static class Frames
    {
        public const int ChunkSize = 3500;

        /// <summary>Keeps frames pure ASCII: every char above 0x7E in a JSON text (only legal inside string literals) becomes \uXXXX.</summary>
        public static string EscapeNonAscii(string json)
        {
            if (json == null) return "";
            bool any = false; foreach (char ch in json) if (ch > 0x7E) { any = true; break; }
            if (!any) return json;
            var sb = new StringBuilder(json.Length + 32);
            foreach (char ch in json) { if (ch > 0x7E) sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch); }
            return sb.ToString();
        }

        public static List<string> Encode(long msgId, string json, int chunk = ChunkSize)
        {
            if (chunk < 2) throw new ArgumentOutOfRangeException("chunk");
            json = json ?? "";
            var pieces = new List<string>(); int pos = 0;
            do
            {
                int len = Math.Min(chunk, json.Length - pos);
                // do not split a surrogate pair across two frames
                if (len > 0 && pos + len < json.Length && char.IsHighSurrogate(json[pos + len - 1])) len--;
                pieces.Add(json.Substring(pos, len)); pos += len;
            } while (pos < json.Length);
            var res = new List<string>(pieces.Count);
            for (int i = 0; i < pieces.Count; i++) res.Add("HP1|" + msgId + "|" + (i + 1) + "|" + pieces.Count + "|" + pieces[i]);
            return res;
        }
    }

    /// <summary>Panel side reassembly (used by tests and tools; the panel app has its own TypeScript twin).</summary>
    public sealed class FrameAssembler
    {
        private long _id = -1; private int _parts, _next; private StringBuilder _sb;
        /// <summary>True when a gap or a new message interrupted one: the caller should send hello.</summary>
        public bool NeedHello;

        /// <summary>Returns the complete JSON when the last part arrives, else null.</summary>
        public string Push(string frame)
        {
            if (frame == null || !frame.StartsWith("HP1|", StringComparison.Ordinal)) return null;
            var p = frame.Split(new[] { '|' }, 5);
            long id; int part, parts;
            if (p.Length != 5 || !long.TryParse(p[1], out id) || !int.TryParse(p[2], out part) || !int.TryParse(p[3], out parts) || parts < 1) return null;
            if (_sb != null && id != _id) { _sb = null; NeedHello = true; }   // new message before the old one completed
            if (_sb == null)
            {
                if (part != 1) { NeedHello = true; return null; }
                _id = id; _parts = parts; _next = 1; _sb = new StringBuilder();
            }
            if (part != _next) { _sb = null; NeedHello = true; return null; }
            _sb.Append(p[4]); _next++;
            if (part == _parts) { var s = _sb.ToString(); _sb = null; return s; }
            return null;
        }
    }
}
