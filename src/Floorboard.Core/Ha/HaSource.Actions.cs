using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Ha
{
    /// <summary>Quick actions (STATE-BUS v1.21): scripts and buttons the owner opted in to, served next to the scenes.</summary>
    public sealed partial class HaSource
    {
        /// <summary>script.*, button.* and input_button.* stay hidden unless ha.actions names them (or IncludeScripts is on, for scripts). Config and diagnostic entities never show.</summary>
        private bool IsActionExposed(string eid)
        {
            string dom = Domain(eid);
            if (dom != "script" && dom != "button" && dom != "input_button") return false;
            if (IsConfigOrDiagnostic(eid)) return false;
            return (dom == "script" && _o.IncludeScripts) || _act.Any(r => r.IsMatch(eid));
        }

        private Entity BuildAction(int id, string eid, JObject st, string name, string state)
        {
            string dom = Domain(eid);
            return new Scene
            {
                Id = id, Name = name, Type = dom == "scene" ? "scene" : dom == "script" ? "script" : "button", RoomId = RoomOf(eid), Active = IsSceneActive(eid), LastTriggered = SceneLastTriggeredMs(eid, st),
                Confirm = _confirmAct.Any(r => r.IsMatch(eid)), Running = dom == "script" && state == "on",
            };
        }

        /// <summary>Recalls a scene, starts a script or presses a button.</summary>
        public Task RecallSceneAsync(int id, CancellationToken ct = default(CancellationToken))
        {
            string e = EntityOf(id, "scene", "script", "button", "input_button"), dom = Domain(e);
            return CallServiceAsync(dom, dom == "button" || dom == "input_button" ? "press" : "turn_on", e, null, ct);
        }
    }
}
