using System;
using Floorboard.Core.Floorplan;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.FloorplanTests
{
    /// <summary>devices[].icon, x2/y2 and points (docs/FLOORPLAN.md): strip lights drawn as a line.</summary>
    public class StripLightTests
    {
        const string Doc = "{\"version\":1,\"floors\":[{\"id\":\"g\",\"name\":\"Ground\",\"svg\":\"floorplans/g.svg\"}],\"devices\":[{\"kind\":\"light\",\"name\":\"Cabinet\",\"x\":10,\"y\":20}]}";

        static string With(Action<JObject> edit) { var o = JObject.Parse(Doc); edit((JObject)o["devices"][0]); return o.ToString(Newtonsoft.Json.Formatting.None); }
        static void Good(Action<JObject> edit) { Assert.Null(FloorplanStore.ValidateJson(With(edit))); }
        static void Bad(Action<JObject> edit, string contains) { var e = FloorplanStore.ValidateJson(With(edit)); Assert.NotNull(e); Assert.Contains(contains, e); }
        static JArray Points(int n) { var a = new JArray(); for (int i = 0; i < n; i++) a.Add(new JArray(i, i + 0.5)); return a; }

        [Fact] public void AcceptsTwoPointLine() { Good(d => { d["icon"] = "strip"; d["x2"] = 200; d["y2"] = 20.5; }); }
        [Theory] [InlineData(2)] [InlineData(3)] [InlineData(32)]
        public void AcceptsPolyline(int n) { Good(d => { d["icon"] = "strip"; d["points"] = Points(n); }); }
        [Fact] public void NullMeansAbsent() { Good(d => { d["icon"] = null; d["x2"] = null; d["y2"] = null; d["points"] = null; }); }

        [Theory] [InlineData("")] [InlineData("Strip")] [InlineData("a b")] [InlineData("strip\n")] [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]
        public void RejectsBadIcon(string icon) { Bad(d => d["icon"] = icon, "icon"); }
        [Fact] public void RejectsNonStringIcon() { Bad(d => d["icon"] = 3, "icon"); }

        [Fact] public void RejectsHalfALine()
        {
            Bad(d => d["x2"] = 1, "x2 and y2"); Bad(d => d["y2"] = 1, "x2 and y2");
            Bad(d => { d["x2"] = 1; d["y2"] = null; }, "x2 and y2"); Bad(d => { d["x2"] = 1; d["y2"] = "2"; }, "x2 and y2");
        }

        [Theory] [InlineData(0)] [InlineData(1)] [InlineData(33)]
        public void RejectsPointCount(int n) { Bad(d => d["points"] = Points(n), "points"); }

        [Theory] [InlineData("\"1,2 3,4\"")] [InlineData("[[1,2],[3]]")] [InlineData("[[1,2],[3,4,5]]")] [InlineData("[[1,2],[3,\"4\"]]")] [InlineData("[[1,2],{\"x\":3,\"y\":4}]")] [InlineData("[1,2]")] [InlineData("[[1,2],[1e999,4]]")]
        public void RejectsMalformedPoints(string json) { Bad(d => d["points"] = JToken.Parse(json), "points"); }
    }
}
