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

    /// <summary>Optional: a source with fans (Home Assistant fan.*, STATE-BUS v1.17). The fan.* commands are routed here; without it they are rejected.</summary>
    public interface IFanControl
    {
        Task FanPowerAsync(int id, bool on, CancellationToken ct);
        Task FanSpeedAsync(int id, int percentage, CancellationToken ct);
        Task FanPresetAsync(int id, string presetMode, CancellationToken ct);
        Task FanOscillateAsync(int id, bool oscillating, CancellationToken ct);
        Task FanDirectionAsync(int id, string direction, CancellationToken ct);
    }

    /// <summary>Optional: a source with audio groups (Home Assistant group_members). When the home control implements this, media.join / media.leave /
    /// media.groupVolume are routed to it; without it those commands are rejected.</summary>
    public interface IMediaGroupControl
    {
        Task JoinAsync(int id, int targetId, CancellationToken ct);
        Task LeaveAsync(int id, CancellationToken ct);
        Task GroupVolumeAsync(string groupId, double volume01, CancellationToken ct);
    }

    /// <summary>Optional: a source that can step a media room's volume (devices without an absolute level, such as many TVs). media.volumeStep is routed here; without it it is rejected.</summary>
    public interface IMediaVolumeStepControl
    {
        Task VolumeStepAsync(int id, bool up, CancellationToken ct);
    }

    /// <summary>Optional: a source with an alarm panel (Home Assistant alarm_control_panel). alarm.arm / alarm.disarm are routed here; without it they are rejected.
    /// The code is passed straight to the source and must never be logged, stored or echoed.</summary>
    public interface ISecurityControl
    {
        /// <param name="mode">away, home, night, vacation or custom_bypass (already validated against the panel's modes).</param>
        /// <param name="code">The user's code, or null when none was typed.</param>
        Task ArmAsync(int id, string mode, string code, CancellationToken ct);
        Task DisarmAsync(int id, string code, CancellationToken ct);
    }

    /// <summary>Optional: a source with door locks (Home Assistant lock.*, STATE-BUS v1.18). Codes are never logged, stored or echoed.</summary>
    public interface ILockControl
    {
        Task LockAsync(int id, string code, CancellationToken ct);
        Task UnlockAsync(int id, string code, CancellationToken ct);
    }

    /// <summary>Optional: a source with shades, blinds, garage doors and gates (Home Assistant cover.*, STATE-BUS v1.19).</summary>
    public interface ICoverControl
    {
        Task OpenCoverAsync(int id, CancellationToken ct);
        Task CloseCoverAsync(int id, CancellationToken ct);
        Task StopCoverAsync(int id, CancellationToken ct);
        Task SetCoverPositionAsync(int id, int position, CancellationToken ct);
        Task SetCoverTiltAsync(int id, int tilt, CancellationToken ct);
    }

    /// <summary>Optional: thermostat fan, preset and swing modes (STATE-BUS v1.20).</summary>
    public interface IClimateExtras
    {
        Task SetFanModeAsync(int id, string mode, CancellationToken ct);
        Task SetPresetModeAsync(int id, string mode, CancellationToken ct);
        Task SetSwingModeAsync(int id, string mode, CancellationToken ct);
    }

    /// <summary>Optional: light colour temperature (Kelvin), HS colour, and effects (STATE-BUS v1.23).</summary>
    public interface ILightColorControl
    {
        Task SetLightColorAsync(int id, int? kelvin, double? hue, double? sat, string effect, CancellationToken ct);
    }

    /// <summary>Optional: opt-in non-light switches and outlets (STATE-BUS v1.25).</summary>
    public interface ISwitchControl
    {
        Task SwitchOnAsync(int id, CancellationToken ct);
        Task SwitchOffAsync(int id, CancellationToken ct);
    }

    /// <summary>Optional host-level action PIN verifier for risky commands (unlock, guarded cover open). Never logs or echoes the PIN.</summary>
    public interface IActionPinVerifier
    {
        bool IsRequired { get; }
        /// <summary>Null when allowed (either no PIN is set or the PIN matches); otherwise a user-safe rejection reason.</summary>
        string Verify(string clientKey, string pin);
    }

    public sealed class FloorboardException : Exception
    {
        public int Status;
        public FloorboardException(string m, int status = 0) : base(m) { Status = status; }
    }
}
