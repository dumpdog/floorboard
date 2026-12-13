using System.Collections.Generic;
using System.Linq;
using Floorboard.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests
{
    public class ModelTests
    {
        static HomeModel Loaded() { var m = new HomeModel(); SampleHouse.Load(m); return m; }

        [Fact]
        public void LoadCounts() { var m = Loaded(); Assert.Equal(8, m.Rooms.Count); Assert.Equal(4, m.Lights.Count); Assert.Equal(8, m.Scenes.Count); Assert.Equal(5, m.Media.Count); }

        [Fact]
        public void SecondIdenticalLoadRaisesNothing()
        {
            var m = Loaded(); long seq = m.Seq; int raised = 0; m.Changed += (s, d) => raised++;
            Assert.Empty(m.Replace(m.Lights.Select(l => (Entity)l.Clone()).ToList()));
            Assert.Equal(0, raised); Assert.Equal(seq, m.Seq);
        }

        [Fact]
        public void ChangeProducesOnlyRealDeltasWithSeq()
        {
            var m = Loaded(); var got = new List<Delta>(); long seq = 0; m.Changed += (s, d) => { seq = s; got.AddRange(d); };
            var l = m.GetLight(53430); l.Level = 0.3; l.On = true;
            m.Upsert(l);
            Assert.Equal(2, got.Count); Assert.Contains(got, d => d.Kind == "light" && d.Id == 53430 && d.Prop == "level" && (double)d.Value == 0.3);
            Assert.Contains(got, d => d.Prop == "on" && (bool)d.Value);
            Assert.Equal(m.Seq, seq);
        }

        [Fact]
        public void MediaSourceListChangeDetected()
        {
            var m = Loaded(); var list = m.Media.Select(x => x.Clone()).ToList();
            list.Single(x => x.Id == 52434).Sources.RemoveAt(0);
            var d = m.Replace(list.Cast<Entity>());
            Assert.Single(d); Assert.Equal("sources", d[0].Prop);
        }

        [Fact]
        public void GroupIdAndSourcePlayerIdAreSetByTheSource()
        {
            var m = Loaded(); var r = m.Media.Single(x => x.Id == 52434).Clone();
            Assert.Equal("", r.GroupId); r.GroupIdOverride = "g7"; r.Sources[0].PlayerId = "p1";
            var d = m.Replace(new List<Entity> { r });
            Assert.Contains(d, x => x.Prop == "groupId" && (string)x.Value == "g7"); Assert.Contains(d, x => x.Prop == "sources");
            Assert.Equal("p1", (string)JObject.Parse(Wire.Snapshot(m))["media"].Single(x => (int)x["id"] == 52434)["sources"][0]["playerId"]);
        }

        [Fact]
        public void RemovedAndEmptyAnswer()
        {
            var m = Loaded();
            Assert.Empty(m.Replace(new List<Entity>())); Assert.Equal(4, m.Lights.Count);   // empty = failed read, keep the model
            var one = m.Lights.Take(1).Cast<Entity>().ToList();
            var d = m.Replace(one);
            Assert.Equal(3, d.Count(x => x.Prop == "_removed")); Assert.Single(m.Lights);
        }

        [Fact]
        public void WireShapes()
        {
            var m = Loaded();
            var snap = JObject.Parse(Wire.Snapshot(m));
            Assert.Equal(1, (int)snap["v"]); Assert.Equal("snapshot", (string)snap["type"]);
            Assert.Equal(8, snap["rooms"].Count()); Assert.Equal(4, snap["lights"].Count()); Assert.Equal(8, snap["scenes"].Count()); Assert.Equal(5, snap["media"].Count());
            var patio = snap["media"].Single(x => (int)x["id"] == 52434);
            Assert.Equal(0.22, (double)patio["volume"]); Assert.Equal("on", (string)patio["power"]); Assert.Equal("discrete", (string)patio["volumeControl"]); Assert.Empty(snap["players"]); Assert.Equal(3, patio["sources"].Count());
            var d = JObject.Parse(Wire.DeltaJson(7, new[] { new Delta { Kind = "light", Id = 53430, Prop = "level", Value = 0.3 } }));
            Assert.Equal("delta", (string)d["type"]); Assert.Equal(7, (long)d["seq"]);
            Assert.Equal(53430, (int)d["changes"][0]["id"]); Assert.Equal("level", (string)d["changes"][0]["prop"]); Assert.Equal(0.3, (double)d["changes"][0]["value"]);
            Assert.Null(Wire.Dump("nope", m));
        }

        [Fact]
        public void WirePanelDefaultsSnapshotAndMessage()
        {
            var m = Loaded();
            var without = JObject.Parse(Wire.Snapshot(m));
            Assert.Null(without["panelDefaults"]);

            var pd = new JObject { ["style"] = "studio", ["theme"] = "light" };
            var with = JObject.Parse(Wire.Snapshot(m, panelDefaults: pd));
            Assert.Equal("studio", (string)with["panelDefaults"]["style"]);
            Assert.Equal("light", (string)with["panelDefaults"]["theme"]);

            var msg = JObject.Parse(Wire.PanelDefaultsMsg("studio", "light"));
            Assert.Equal(1, (int)msg["v"]);
            Assert.Equal("panelDefaults", (string)msg["type"]);
            Assert.Equal("studio", (string)msg["style"]);
            Assert.Equal("light", (string)msg["theme"]);
        }

        [Fact]
        public void WebSocketFrameIsMaskedAndSized()
        {
            var f = RawWebSocket.BuildClientFrame(1, System.Text.Encoding.UTF8.GetBytes("hi"));
            Assert.Equal(0x81, f[0]); Assert.Equal(0x80 | 2, f[1]); Assert.Equal(2 + 4 + 2, f.Length);
            var big = RawWebSocket.BuildClientFrame(1, new byte[300]); Assert.Equal(0x80 | 126, big[1]); Assert.Equal(300, (big[2] << 8) | big[3]);
        }
    }
}
