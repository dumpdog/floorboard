using System;
using Floorboard.Core.Floorplan;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.FloorplanTests
{
    /// <summary>floors[].level and floors[].short (docs/FLOORPLAN.md): optional, validated when present.</summary>
    public class FloorLevelTests
    {
        const string Two = "{\"version\":1,\"floors\":[{\"id\":\"g\",\"name\":\"Ground\",\"svg\":\"floorplans/g.svg\",\"level\":0},{\"id\":\"u\",\"name\":\"Upstairs\",\"svg\":\"floorplans/u.svg\",\"level\":1,\"short\":\"2F\"}],\"rooms\":[{\"floorId\":\"u\",\"svgId\":\"room-a\",\"roomName\":\"Loft\"}],\"devices\":[{\"kind\":\"light\",\"name\":\"Lamp\",\"x\":1,\"y\":2,\"floorId\":\"u\"}]}";

        static string With(Action<JObject> edit) { var o = JObject.Parse(Two); edit(o); return o.ToString(Newtonsoft.Json.Formatting.None); }
        static void Bad(string json, string contains) { var e = FloorplanStore.ValidateJson(json); Assert.NotNull(e); Assert.Contains(contains, e); }
        static JObject Floor(JObject o, int i) { return (JObject)o["floors"][i]; }

        [Fact] public void AcceptsLevelsAndShortLabels() { Assert.Null(FloorplanStore.ValidateJson(Two)); }

        [Fact] public void LevelAndShortAreOptional() { Assert.Null(FloorplanStore.ValidateJson(With(o => { Floor(o, 0).Remove("level"); Floor(o, 1).Remove("level"); Floor(o, 1).Remove("short"); }))); }

        [Theory]
        [InlineData(-1)] [InlineData(-9)] [InlineData(0)] [InlineData(99)]
        public void AcceptsLevelsInRange(int level) { Assert.Null(FloorplanStore.ValidateJson(With(o => Floor(o, 0)["level"] = level))); }

        [Fact] public void RejectsLevelsOutOfRange() { Bad(With(o => Floor(o, 0)["level"] = -10), "level"); Bad(With(o => Floor(o, 0)["level"] = 100), "level"); }

        [Fact] public void RejectsLevelThatIsNotAWholeNumber() { Bad(With(o => Floor(o, 0)["level"] = 1.5), "level"); Bad(With(o => Floor(o, 0)["level"] = "1"), "level"); Bad(With(o => Floor(o, 0)["level"] = true), "level"); }

        [Fact] public void RejectsBadShortLabels() { Bad(With(o => Floor(o, 1)["short"] = ""), "short"); Bad(With(o => Floor(o, 1)["short"] = "ABCD"), "short"); Bad(With(o => Floor(o, 1)["short"] = 2), "short"); Bad(With(o => Floor(o, 1)["short"] = "a\u0007"), "short"); }

        [Fact] public void TwoFloorsMayShareALevel() { Assert.Null(FloorplanStore.ValidateJson(With(o => Floor(o, 1)["level"] = 0))); }

        [Fact] public void DevicesAndRoomsMustPointAtAFloorThatExists() { Bad(With(o => ((JObject)o["devices"][0])["floorId"] = "nope"), "floorId"); Bad(With(o => ((JObject)o["rooms"][0])["floorId"] = "nope"), "floorId"); }
    }
}
