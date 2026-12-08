using System;
using System.Threading;
using System.Threading.Tasks;

namespace Floorboard.Core
{
    /// <summary>
    /// What the state bus needs from a home source (lights, scenes, media rooms): the live model plus the commands.
    /// <see cref="Floorboard.Core.Ha.HaSource"/> is the Home Assistant implementation.
    /// </summary>
    public interface IHomeControl
    {
        HomeModel Model { get; }
        Task SetLightLevelAsync(int id, double level01, CancellationToken ct);
        Task LightOnAsync(int id, CancellationToken ct);
        Task LightOffAsync(int id, CancellationToken ct);
        Task RecallSceneAsync(int id, CancellationToken ct);
        Task MediaPowerAsync(int id, bool on, CancellationToken ct);
        Task SelectSourceAsync(int id, int sourceId, CancellationToken ct);
        Task SetVolumeAsync(int id, double volume01, CancellationToken ct);
        Task MuteAsync(int id, CancellationToken ct);
        Task UnmuteAsync(int id, CancellationToken ct);
    }

    /// <summary>Thermostat commands (Home Assistant climate entities in <see cref="Floorboard.Core.Ha.HaSource"/>).</summary>
    public interface IClimateControl
    {
        Task SetSetpointAsync(int id, string which, double value, CancellationToken ct);
        Task SetModeAsync(int id, string mode, CancellationToken ct);
    }

    /// <summary>Optional: a source with audio groups (Home Assistant group_members). When the home control implements this, media.join / media.leave /
    /// media.groupVolume are routed to it; without it those commands are rejected.</summary>
    public interface IMediaGroupControl
    {
        Task JoinAsync(int id, int targetId, CancellationToken ct);
        Task LeaveAsync(int id, CancellationToken ct);
        Task GroupVolumeAsync(string groupId, double volume01, CancellationToken ct);
    }

    public sealed class FloorboardException : Exception
    {
        public int Status;
        public FloorboardException(string m, int status = 0) : base(m) { Status = status; }
    }
}
