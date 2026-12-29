using System;
using Floorboard.Core.Floorplan;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.FloorplanTests
{
    /// <summary>openings[] (docs/FLOORPLAN.md): doors and windows placed on a floor, optional, validated when present.</summary>
    public class OpeningTests
    {
        const string Doc = "{\"version\":1,\"floors\":[{\"id\":\"g\",\"name\":\"Ground\",\"svg\":\"floorplans/g.svg\"},{\"id\":\"u\",\"name\":\"Up\",\"svg\":\"floorplans/u.svg\"}],\"openings\":[" +
            "{\"id\":\"o1\",\"type\":\"door-exterior\",\"floorId\":\"g\",\"x\":10,\"y\":20.5,\"angle\":90,\"length\":60,\"sensor\":\"Front Door\",\"sensorEntity\":\"binary_sensor.front_door\",\"label\":\"Front\",\"flip\":true}," +
            "{\"id\":\"o2\",\"type\":\"window\",\"floorId\":\"u\",\"x\":1,\"y\":2,\"angle\":0,\"length\":80}]}";

        static string With(Action<JObject> edit) { var o = JObject.Parse(Doc); edit(o); return o.ToString(Newtonsoft.Json.Formatting.None); }
        static JObject Op(JObject o, int i) { return (JObject)o["openings"][i]; }
        static void Bad(string json, string contains) { var e = FloorplanStore.ValidateJson(json); Assert.NotNull(e); Assert.Contains(contains, e); }

        [Fact] public void AcceptsOpenings() { Assert.Null(FloorplanStore.ValidateJson(Doc)); }
        [Fact] public void OpeningsAreOptional() { Assert.Null(FloorplanStore.ValidateJson(With(o => o.Remove("openings")))); Assert.Null(FloorplanStore.ValidateJson(With(o => o["openings"] = new JArray()))); }

        [Theory] [InlineData("door-exterior")] [InlineData("door-interior")] [InlineData("door-bifold")] [InlineData("door-garage")] [InlineData("window")]
        public void AcceptsEveryType(string t) { Assert.Null(FloorplanStore.ValidateJson(With(o => Op(o, 0)["type"] = t))); }

        [Fact] public void RejectsUnknownType() { Bad(With(o => Op(o, 0)["type"] = "gate"), "type"); Bad(With(o => Op(o, 0).Remove("type")), "type"); }
        [Fact] public void RejectsNotAnArray() { Bad(With(o => o["openings"] = "x"), "openings"); Bad(With(o => o["openings"] = new JArray(1)), "openings[0]"); }
        [Fact] public void RejectsMissingOrDuplicateIds() { Bad(With(o => Op(o, 0).Remove("id")), "id"); Bad(With(o => Op(o, 1)["id"] = "o1"), "used twice"); }
        [Fact] public void RejectsNonNumericPosition() { Bad(With(o => Op(o, 0)["x"] = "1"), "x and y"); Bad(With(o => Op(o, 0).Remove("y")), "x and y"); }
        [Fact] public void RejectsBadAngle() { Bad(With(o => Op(o, 0)["angle"] = "ninety"), "angle"); }
        [Fact] public void AngleIsOptional() { Assert.Null(FloorplanStore.ValidateJson(With(o => Op(o, 0).Remove("angle")))); }
        [Theory] [InlineData(0)] [InlineData(-5)] [InlineData(20000)]
        public void RejectsBadLength(double len) { Bad(With(o => Op(o, 0)["length"] = len), "length"); }
        [Fact] public void RejectsMissingLength() { Bad(With(o => Op(o, 0).Remove("length")), "length"); }
        [Fact] public void RejectsNonFiniteNumbers() { Bad(Doc.Replace("\"x\":10", "\"x\":1e999"), "x and y"); }
        [Fact] public void FloorMustExist() { Bad(With(o => Op(o, 0)["floorId"] = "nope"), "floorId"); Assert.Null(FloorplanStore.ValidateJson(With(o => Op(o, 0).Remove("floorId")))); }
        [Fact] public void RejectsBadSensorFields() { Bad(With(o => Op(o, 0)["sensor"] = 3), "sensor"); Bad(With(o => Op(o, 0)["label"] = "a\u0007"), "label"); Bad(With(o => Op(o, 0)["sensorEntity"] = "Front Door"), "sensorEntity"); Bad(With(o => Op(o, 0)["flip"] = "yes"), "flip"); }
        [Fact] public void AcceptsALock() { Assert.Null(FloorplanStore.ValidateJson(With(o => { Op(o, 0)["lock"] = new string('a', 120); Op(o, 0)["lockEntity"] = "lock.test_door"; Op(o, 1)["lock"] = null; Op(o, 1)["lockEntity"] = null; }))); }
        [Fact] public void RejectsABadLock() { Bad(With(o => Op(o, 0)["lock"] = 3), "lock"); Bad(With(o => Op(o, 0)["lock"] = new string('a', 121)), "lock"); Bad(With(o => Op(o, 0)["lock"] = "a\u0007"), "lock"); }
        [Theory] [InlineData("cover.test_door")] [InlineData("lock.")] [InlineData("lock.a b")] [InlineData("Test Door")] [InlineData("lock.test\n")]
        public void RejectsABadLockEntity(string e) { Bad(With(o => Op(o, 0)["lockEntity"] = e), "lockEntity"); }
        [Fact] public void RejectsTooMany() { Bad(With(o => { var a = new JArray(); for (int i = 0; i < FloorplanStore.MaxOpenings + 1; i++) a.Add(new JObject { ["id"] = "o" + i, ["type"] = "window", ["x"] = 1, ["y"] = 1, ["length"] = 10 }); o["openings"] = a; }), "too many openings"); }
    }
}