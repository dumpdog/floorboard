using System;
using System.Text.RegularExpressions;

namespace Floorboard.Core.Media
{
    /// <summary>
    /// The art URL contract: the host serves cover art at /api/art/{playerId}/{hash}.
    /// <see cref="Prefix"/> is what the player puts in artUrl; <see cref="TryParse"/> is what the HTTP side uses to read a request path.
    /// </summary>
    public static class ArtRoute
    {
        public const string Prefix = "/api/art/";
        private static readonly Regex Id = new Regex("^[A-Za-z0-9_-]{1,40}$", RegexOptions.Compiled);
        private static readonly Regex Hash = new Regex("^[0-9a-f]{20}$", RegexOptions.Compiled);

        public static string Url(string playerId, string hash) { return Prefix + playerId + "/" + hash; }

        /// <summary>Accepts "/api/art/p/h", "art/p/h" (with or without a query string). False for anything else.</summary>
        public static bool TryParse(string path, out string playerId, out string hash)
        {
            playerId = hash = null;
            if (string.IsNullOrEmpty(path)) return false;
            int q = path.IndexOfAny(new[] { '?', '#' }); if (q >= 0) path = path.Substring(0, q);
            var parts = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return false;
            int n = parts.Length;
            if (parts[n - 3] != "art") return false;
            for (int i = 0; i < n - 3; i++) if (parts[i] != "api") return false;
            if (!Id.IsMatch(parts[n - 2]) || !Hash.IsMatch(parts[n - 1])) return false;
            playerId = parts[n - 2]; hash = parts[n - 1]; return true;
        }

        public const string CacheControl = "public, max-age=86400";
    }
}
