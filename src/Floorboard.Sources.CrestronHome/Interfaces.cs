using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Newtonsoft.Json.Linq;

namespace Floorboard.Sources.CrestronHome
{
    /// <summary>The Configure Pro v2 side: login, push events and device commands.</summary>
    public interface IV2
    {
        bool IsUp { get; }
        DateTime? LastEventUtc { get; }
        string LastError { get; }
        event Action<V2Event> EventReceived;
        event Action<bool> StateChanged;
        Task InvokeAsync(int deviceId, string command, IDictionary<string, object> parameters, CancellationToken ct);
        /// <summary>GET a v2 path (e.g. v2/Devices); the unwrapped Result.</summary>
        Task<JToken> GetAsync(string path, CancellationToken ct);
    }

    /// <summary>The documented Crestron Home REST API.</summary>
    public interface IRest
    {
        string LastError { get; }
        Task<List<Room>> GetRoomsAsync(CancellationToken ct);
        Task<List<Light>> GetLightsAsync(CancellationToken ct);
        Task<List<Scene>> GetScenesAsync(CancellationToken ct);
        Task<List<MediaRoom>> GetMediaRoomsAsync(CancellationToken ct);
        Task SetLightLevelAsync(int id, double level01, CancellationToken ct);
        Task RecallSceneAsync(int id, CancellationToken ct);
        Task MediaPowerAsync(int id, bool on, CancellationToken ct);
        Task SelectSourceAsync(int id, int sourceId, CancellationToken ct);
        Task SetVolumeAsync(int id, double volume01, CancellationToken ct);
        Task MuteAsync(int id, bool mute, CancellationToken ct);
    }
}
