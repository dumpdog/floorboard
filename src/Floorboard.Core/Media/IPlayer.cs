using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>
    /// What <see cref="PlayerHub"/> needs from one player: state, change events, the player.* commands and art. Implemented by
    /// <see cref="PlexampPlayer"/> (kind "plexamp") and <see cref="HaMediaPlayer"/> (kind "ha", any Home Assistant media_player).
    /// </summary>
    public interface IPlayer : IDisposable
    {
        string Id { get; }
        /// <summary>A snapshot copy.</summary>
        PlayerState State { get; }
        event Action<IReadOnlyList<PlayerDelta>> Changed;
        event Action<JObject> Message;
        void Start();
        void Stop();
        /// <summary>player.transport / mode / volume / browse / search / play. Failures raise an error Message (carrying the reqId) instead of throwing; cancellation throws.</summary>
        Task HandleCommandAsync(JObject cmd, CancellationToken ct);
        /// <summary>Art bytes for the hash in an art URL this player handed out; null when unknown.</summary>
        Task<ArtResult> GetArtAsync(string hash, CancellationToken ct);
    }

    /// <summary>A player whose music library can be browsed and searched in the Plexamp path scheme (used by a HA player to show the Plex library).</summary>
    public interface ILibrarySource
    {
        Task<BrowseResult> BrowseAsync(string path, int start, int count, CancellationToken ct);
        Task<BrowseResult> SearchAsync(string query, int perHub, CancellationToken ct);
    }
}
