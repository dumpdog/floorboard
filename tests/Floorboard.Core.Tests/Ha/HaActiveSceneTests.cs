using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    /// <summary>Active scenes and when a scene last ran (STATE-BUS v1.27). All entities are invented.</summary>
    public partial class HaTests
    {
        const string RanAt = "2026-12-29T18:10:00.123456+00:00";
        static readonly long RanAtMs = new DateTimeOffset(2026, 12, 29, 18, 10, 0, 123, TimeSpan.Zero).ToUnixTimeMilliseconds();

        static JObject SceneCfg(string entities) { return new JObject { ["id"] = "1", ["name"] = "Test", ["entities"] = JObject.Parse(entities.Replace('\'', '"')) }; }

        /// <summary>One scene with the given entity in it: is it active while the entity is in the given state?</summary>
        static bool Active(string eid, string target, string state, string attrs)
        {
            var ha = HaSource.Create(new HaOptions { Url = "http://ha.local:8123", Token = "tok" });
            ha.Apply(new JArray(HaFx.S("scene.test_one", "unknown", new { id = "1" }), HaFx.S(eid, state, JObject.Parse(attrs.Replace('\'', '"')))), new JArray(), new JArray(), new JArray(), new JObject());
            Assert.False(ha.Model.Scenes.Single().Active);   // contents not known yet
            ha.ApplySceneConfig("scene.test_one", SceneCfg("{'" + eid + "':" + target + "}"));
            return ha.Model.Scenes.Single().Active;
        }

        [Theory]
        // brightness
        [InlineData("{'state':'on','brightness':100}", "on", "{'brightness':113}", true)]
        [InlineData("{'state':'on','brightness':100}", "on", "{'brightness':87}", true)]
        [InlineData("{'state':'on','brightness':100}", "on", "{'brightness':120}", false)]
        [InlineData("{'state':'on','brightness':100}", "on", "{'brightness':80}", false)]
        [InlineData("{'state':'on','brightness':100}", "on", "{'brightness':null}", false)]
        [InlineData("{'state':'on','brightness':100}", "off", "{}", false)]
        [InlineData("{'state':'on'}", "on", "{'brightness':7}", true)]
        // off is off, whatever else the scene stored; the short forms
        [InlineData("{'state':'off','brightness':100,'color_temp_kelvin':2700,'effect':'Candle'}", "off", "{'brightness':null}", true)]
        [InlineData("{'state':'off'}", "on", "{'brightness':100}", false)]
        [InlineData("{'state':'off'}", "unavailable", "{}", false)]
        [InlineData("'on'", "on", "{}", true)] [InlineData("true", "on", "{}", true)] [InlineData("false", "on", "{}", false)]
        // colour temperature
        [InlineData("{'state':'on','color_temp_kelvin':2700}", "on", "{'color_temp_kelvin':2850}", true)]
        [InlineData("{'state':'on','color_temp_kelvin':2700}", "on", "{'color_temp_kelvin':2550}", true)]
        [InlineData("{'state':'on','color_temp_kelvin':2700}", "on", "{'color_temp_kelvin':3000}", false)]
        [InlineData("{'state':'on','color_temp_kelvin':2700}", "on", "{'color_temp_kelvin':null,'hs_color':[28,65]}", false)]
        [InlineData("{'state':'on','color_temp_kelvin':2700,'hs_color':[200,90]}", "on", "{'color_temp_kelvin':2700,'hs_color':[28,65]}", true)]   // the colour temperature wins
        // hue goes round
        [InlineData("{'state':'on','hs_color':[358,80]}", "on", "{'hs_color':[3,80]}", true)]
        [InlineData("{'state':'on','hs_color':[3,80]}", "on", "{'hs_color':[358,80]}", true)]
        [InlineData("{'state':'on','hs_color':[358,80]}", "on", "{'hs_color':[20,80]}", false)]
        [InlineData("{'state':'on','hs_color':[120,80]}", "on", "{'hs_color':[135,90]}", true)]
        [InlineData("{'state':'on','hs_color':[120,80]}", "on", "{'hs_color':[120,69]}", false)]
        [InlineData("{'state':'on','hs_color':[120,80]}", "on", "{}", false)]
        // effect
        [InlineData("{'state':'on','effect':'Rainbow'}", "on", "{'effect':'rainbow'}", true)]
        [InlineData("{'state':'on','effect':'Rainbow'}", "on", "{'effect':'Candle'}", false)]
        [InlineData("{'state':'on','effect':'Rainbow'}", "on", "{}", false)]
        [InlineData("{'state':'on','effect':'Rainbow','hs_color':[120,80]}", "on", "{'effect':'Rainbow','hs_color':[10,20]}", true)]   // an effect changes the colour all the time
        [InlineData("{'state':'on','effect':'none'}", "on", "{'effect':'Candle'}", true)] [InlineData("{'state':'on','effect':'off'}", "on", "{}", true)]
        public void LightInASceneIsMatched(string target, string state, string attrs, bool want) { Assert.Equal(want, Active("light.test_lamp", target, state, attrs)); }

        [Theory]
        [InlineData("cover.test_shade", "{'state':'open','current_position':50}", "open", "{'current_position':55}", true)]
        [InlineData("cover.test_shade", "{'state':'open','current_position':50}", "open", "{'current_position':44}", false)]
        [InlineData("cover.test_shade", "{'state':'open','position':50,'tilt_position':20}", "open", "{'current_position':50,'current_tilt_position':25}", true)]
        [InlineData("cover.test_shade", "{'state':'open','current_position':50,'current_tilt_position':20}", "open", "{'current_position':50,'current_tilt_position':30}", false)]
        [InlineData("cover.test_shade", "{'state':'closed','current_position':50}", "closed", "{'current_position':0}", true)]
        [InlineData("fan.test_fan", "{'state':'on','percentage':60}", "on", "{'percentage':65}", true)]
        [InlineData("fan.test_fan", "{'state':'on','percentage':60}", "on", "{'percentage':66}", false)]
        [InlineData("fan.test_fan", "{'state':'off','percentage':60}", "off", "{'percentage':0}", true)]
        [InlineData("climate.test_hall", "{'state':'heat','temperature':21}", "heat", "{'temperature':21.5}", true)]
        [InlineData("climate.test_hall", "{'state':'heat','temperature':21}", "heat", "{'temperature':22}", false)]
        [InlineData("climate.test_hall", "{'state':'heat_cool','target_temp_low':20,'target_temp_high':24}", "heat_cool", "{'target_temp_low':20,'target_temp_high':25}", false)]
        [InlineData("climate.test_hall", "{'state':'heat','temperature':21}", "cool", "{'temperature':21}", false)]
        [InlineData("switch.test_plug", "{'state':'on'}", "on", "{}", true)] [InlineData("switch.test_plug", "{'state':'on'}", "off", "{}", false)]
        [InlineData("input_boolean.test_guest", "{'state':'off'}", "off", "{}", true)] [InlineData("lock.test_door", "{'state':'locked'}", "unlocked", "{}", false)]
        [InlineData("media_player.test_tv", "{'state':'playing','volume_level':0.9}", "playing", "{'volume_level':0.1}", true)]
        public void OtherDevicesInASceneAreMatched(string eid, string target, string state, string attrs, bool want) { Assert.Equal(want, Active(eid, target, state, attrs)); }

        [Fact]
        public void EveryEntityOfTheSceneMustMatch()
        {
            var ha = HaSource.Create(new HaOptions { Url = "http://ha.local:8123", Token = "tok" });
            ha.Apply(new JArray(HaFx.S("scene.test_one", RanAt), HaFx.S("light.test_a", "on"), HaFx.S("light.test_b", "off")), new JArray(), new JArray(), new JArray(), new JObject());
            Func<string, bool> with = e => { ha.ApplySceneConfig("scene.test_one", SceneCfg(e)); return ha.Model.Scenes.Single().Active; };
            Assert.True(with("{'light.test_a':{'state':'on'},'light.test_b':{'state':'off'}}"));
            Assert.False(with("{'light.test_a':{'state':'on'},'light.test_b':{'state':'on'}}"));
            Assert.False(with("{'light.test_a':{'state':'on'},'light.test_gone':{'state':'off'}}"));   // not in Home Assistant
            Assert.True(with("{'light.test_a':{'state':'on'}}"));
            Assert.False(with("{}"));
            Assert.False(with("{'scene.test_one':{'state':'on'}}"));   // a scene that contains itself does no harm
            Assert.True(with("{'light.test_a':{'state':'on'}}")); ha.ApplySceneConfig("scene.test_one", null); Assert.False(ha.Model.Scenes.Single().Active);
        }

        // ---- a whole session ----

        static JToken SceneHouse(string type)
        {
            if (type == "get_states") return new JArray(
                HaFx.S("light.test_lamp", "on", new { friendly_name = "Test Lamp", brightness = 100 }),
                HaFx.S("scene.test_a", RanAt, new { friendly_name = "A", id = "101" }), HaFx.S("scene.test_b", "unknown", new { friendly_name = "B", id = "102" }),
                HaFx.S("scene.test_c", "unavailable", new { friendly_name = "C", id = "103" }), HaFx.S("scene.test_yaml", "unknown", new { friendly_name = "Yaml" }),
                HaFx.S("script.test_run", RanAt, new { friendly_name = "Run", id = "104" }));
            return type == "config/entity_registry/list" ? new JArray() : HaFx.Answer(type);
        }

        const string LampOn = "{\"id\":\"101\",\"entities\":{\"light.test_lamp\":{\"state\":\"on\",\"brightness\":100}}}";

        static Action<HaOptions> Configs(List<string> asked, Func<string, Tuple<int, string>> answer)
        { return o => { o.IncludeScripts = true; o.SceneConfigFetch = (id, ct) => { lock (asked) asked.Add(id); return Task.FromResult(answer(id)); }; }; }
        static string[] Asked(List<string> asked) { lock (asked) return asked.ToArray(); }

        [Fact]
        public async Task LastTriggeredIsTheStateOfTheScene()
        {
            using (var r = await Rig.Start(Configs(new List<string>(), id => Tuple.Create(404, "")), SceneHouse))
            {
                Assert.Equal(RanAtMs, SceneNamed(r, "A").LastTriggered); Assert.Equal(0, SceneNamed(r, "B").LastTriggered); Assert.Equal(0, SceneNamed(r, "C").LastTriggered);
                Assert.Equal(0, SceneNamed(r, "Run").LastTriggered);   // scenes only
                var wire = (JArray)JObject.Parse(Wire.Snapshot(r.Ha.Model))["scenes"]; Assert.Equal(RanAtMs, (long)wire.Single(s => (string)s["name"] == "A")["lastTriggered"]);
                PushState(r, "scene.test_b", HaFx.S("scene.test_b", RanAt, new { friendly_name = "B", id = "102" }, "2026-12-29T18:10:00+00:00"));
                Assert.True(await Until(() => SceneNamed(r, "B").LastTriggered == RanAtMs));
            }
        }

        [Fact]
        public async Task ActiveFollowsTheLightsLive()
        {
            var asked = new List<string>();
            using (var r = await Rig.Start(Configs(asked, id => id == "101" ? Tuple.Create(200, LampOn) : id == "102" ? Tuple.Create(200, "not json") : Tuple.Create(200, "{\"entities\":{}}")), SceneHouse))
            {
                Assert.True(await Until(() => SceneNamed(r, "A").Active));
                Assert.True(await Until(() => Asked(asked).Length == 3)); Assert.Equal(new[] { "101", "102", "103" }, Asked(asked).OrderBy(x => x));   // editor scenes only
                Assert.False(SceneNamed(r, "B").Active); Assert.False(SceneNamed(r, "C").Active);
                var deltas = new List<Delta>(); r.Ha.Model.Changed += (s, d) => { lock (deltas) deltas.AddRange(d.Where(x => x.Kind == "scene")); };
                PushState(r, "light.test_lamp", HaFx.S("light.test_lamp", "off", new { friendly_name = "Test Lamp" }, "2026-12-07T01:00:01+00:00"));
                Assert.True(await Until(() => !SceneNamed(r, "A").Active));
                PushState(r, "light.test_lamp", HaFx.S("light.test_lamp", "on", new { friendly_name = "Test Lamp", brightness = 105 }, "2026-12-07T01:00:02+00:00"));
                Assert.True(await Until(() => SceneNamed(r, "A").Active));
                PushState(r, "light.test_lamp", JValue.CreateNull());
                Assert.True(await Until(() => !SceneNamed(r, "A").Active));
                Assert.True(await Until(() => { lock (deltas) return deltas.Count == 3; }));
                lock (deltas) { Assert.All(deltas, d => { Assert.Equal("active", d.Prop); Assert.Equal(SceneNamed(r, "A").Id, d.Id); }); Assert.Equal(new object[] { false, true, false }, deltas.Select(d => d.Value)); }
            }
        }

        [Fact]
        public async Task SceneWithoutAConfigIsNeverActive()
        {
            var asked = new List<string>();
            using (var r = await Rig.Start(Configs(asked, id => id == "103" ? Tuple.Create(200, LampOn) : Tuple.Create(404, "")), SceneHouse))
            {
                Assert.True(await Until(() => SceneNamed(r, "C").Active));   // the ones that are not found do not stop the read
                Assert.Equal(3, Asked(asked).Length); Assert.False(SceneNamed(r, "A").Active); Assert.False(SceneNamed(r, "B").Active);
            }
        }

        [Theory]
        [InlineData(401)] [InlineData(403)]
        public async Task RefusedTokenStopsReadingUntilReconnect(int status)
        {
            var asked = new List<string>(); int code = status;
            using (var r = await Rig.Start(Configs(asked, id => Tuple.Create(code, code == 200 ? LampOn : "")), SceneHouse))
            {
                Func<string[]> lines = () => r.Logs.ToArray().Where(l => l != null && l.Contains("lacks admin rights")).ToArray();
                Assert.True(await Until(() => lines().Length == 1)); Assert.Single(Asked(asked)); Assert.All(r.Ha.Model.Scenes, s => Assert.False(s.Active));
                int loads = 0; r.Ha.Loaded += () => loads++;   // a registry change reads everything again, but not the scenes
                r.Sock.Push("{\"type\":\"event\",\"event\":{\"event_type\":\"entity_registry_updated\",\"data\":{}}}");
                Assert.True(await Until(() => loads == 1)); await Task.Delay(50);
                Assert.Single(Asked(asked)); Assert.Single(lines());
                code = 200; r.Sock.Close();
                Assert.True(await Until(() => SceneNamed(r, "A").Active)); Assert.Equal(4, Asked(asked).Length);
            }
        }

        [Fact]
        public async Task FailedReadDoesNotStopTheHomeAndKeepsWhatWasKnown()
        {
            var asked = new List<string>(); bool fail = false;
            using (var r = await Rig.Start(Configs(asked, id => { if (fail) throw new System.IO.IOException("no route"); return Tuple.Create(200, LampOn); }), SceneHouse))
            {
                Assert.True(await Until(() => SceneNamed(r, "A").Active)); fail = true;
                r.Sock.Push("{\"type\":\"event\",\"event\":{\"event_type\":\"entity_registry_updated\",\"data\":{}}}");
                Assert.True(await Until(() => r.Logs.ToArray().Any(l => l != null && l.Contains("scene config") && l.Contains("no route"))));
                Assert.Equal(4, Asked(asked).Length); Assert.True(r.Ha.IsUp); Assert.True(SceneNamed(r, "A").Active);
                Assert.DoesNotContain(r.Logs.ToArray(), l => l != null && l.Contains("tok "));
            }
        }

        [Fact]
        public async Task SlowConfigsDoNotDelayTheStart()
        {
            var never = new TaskCompletionSource<Tuple<int, string>>();
            using (var r = await Rig.Start(o => o.SceneConfigFetch = (id, ct) => never.Task, SceneHouse)) { Assert.True(r.Ha.IsUp); Assert.False(SceneNamed(r, "A").Active); }
        }

        [Fact]
        public async Task DefaultFetchAsksHomeAssistantWithTheToken()
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start();
            try
            {
                string request = "";
                var server = Task.Run(async () =>
                {
                    while (true)
                        using (var c = await l.AcceptTcpClientAsync())
                        {
                            var s = c.GetStream(); var buf = new byte[4096]; string req = "";
                            while (!req.Contains("\r\n\r\n")) { int n = await s.ReadAsync(buf, 0, buf.Length); if (n == 0) break; req += System.Text.Encoding.ASCII.GetString(buf, 0, n); }
                            bool a = req.Contains("/api/config/scene/config/101 "); if (a) request = req;
                            string body = a ? LampOn : "{}";
                            var res = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 " + (a ? "200 OK" : "404 Not Found") + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body);
                            await s.WriteAsync(res, 0, res.Length);
                        }
                });
                using (var r = await Rig.Start(o => o.Url = "http://127.0.0.1:" + ((System.Net.IPEndPoint)l.LocalEndpoint).Port + "/", SceneHouse))
                {
                    Assert.True(await Until(() => SceneNamed(r, "A").Active)); Assert.False(SceneNamed(r, "B").Active);
                    Assert.StartsWith("GET /api/config/scene/config/101 ", request); Assert.Contains("Authorization: Bearer tok\r\n", request);
                }
            }
            finally { l.Stop(); }
        }
    }
}
