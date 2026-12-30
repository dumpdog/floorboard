using System;
using System.Collections.Generic;

namespace Floorboard.Core.Ha
{
    /// <summary>Settings for <see cref="HaSource"/>. The token is never logged.</summary>
    public sealed class HaOptions
    {
        /// <summary>Base URL of Home Assistant, e.g. http://homeassistant.local:8123 (https is wss).</summary>
        public string Url = "";
        /// <summary>Long-lived access token.</summary>
        public string Token = "";
        public Action<string> Log;
        /// <summary>Entity id patterns to keep (exact, or with * wildcards, e.g. "light.kitchen_*"). Empty = everything of the mapped domains.</summary>
        public List<string> Include = new List<string>();
        /// <summary>Entity id patterns to drop (same syntax).</summary>
        public List<string> Exclude = new List<string>();
        /// <summary>Explicit switch.* entity ids to expose as on/off lights. null = heuristic: entity id or friendly name contains "light" or "bulb",
        /// ids ending in "_led" and anything containing "motion" or "cam" are never lights. Empty list = no switches.</summary>
        public List<string> LightSwitches;
        /// <summary>Expose script.* entities as scenes too (default off).</summary>
        public bool IncludeScripts;
        /// <summary>Test seam: creates the websocket. Default <see cref="RawWebSocket"/>.</summary>
        public Func<IWebSocket> SocketFactory;
        public TimeSpan ReconnectMin = TimeSpan.FromSeconds(1), ReconnectMax = TimeSpan.FromSeconds(30);
        /// <summary>Delay before a registry change triggers a full re-read.</summary>
        public TimeSpan ReloadDelay = TimeSpan.FromSeconds(2);
        /// <summary>Security (STATE-BUS v1.8+): when false, alarm.arm / alarm.disarm / lock.unlock / guarded cover.open are refused before anything is sent to Home Assistant.</summary>
        public bool AllowArm = true, AllowDisarm = true;
        public bool AllowUnlock = false, AllowOpenAccess = false;
        /// <summary>Optional delegate reporting whether the host requires an action PIN for risky actions (reflected on Lock.NeedsPin / Cover.NeedsPin).</summary>
        public Func<bool> NeedsActionPin;
        /// <summary>Opt-in entity id glob patterns for script.*, button.*, input_button.* quick actions (STATE-BUS v1.21).</summary>
        public List<string> Actions = new List<string>();
        /// <summary>Entity id glob patterns for scenes/actions that require explicit confirmation (STATE-BUS v1.21).</summary>
        public List<string> ConfirmActions = new List<string>();
        /// <summary>Opt-in entity id glob patterns for non-light switch.* and input_boolean.* entities (STATE-BUS v1.25).</summary>
        public List<string> Switches = new List<string>();
        /// <summary>Test seam for camera fetches (path relative to HA, stream or snapshot). Default: HttpWebRequest with the bearer token.</summary>
        public Func<string, bool, System.Threading.CancellationToken, System.Threading.Tasks.Task<CameraResponse>> CameraOpen;
        /// <summary>Test seam for reading HA scene editor config (/api/config/scene/config/&lt;id&gt;). Returns (httpStatus, body); default uses HttpWebRequest with the bearer token.</summary>
        public Func<string, System.Threading.CancellationToken, System.Threading.Tasks.Task<System.Tuple<int, string>>> SceneConfigFetch;
        public TimeSpan CallTimeout = TimeSpan.FromSeconds(30);
    }
}
