using System;
using System.Linq;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Ha
{
    public partial class HaTests
    {
        static JArray LockStates() { return new JArray(
            HaFx.S("lock.front", "locked", new { friendly_name = "Front Door", battery_level = 87.6, changed_by = "  Keypad  ", code_format = "^\\d{4}$" }),
            HaFx.S("lock.back", "unlocked", new { friendly_name = "Back Door", changed_by = "   ", code_format = "^[A-Z0-9]+$" }),
            HaFx.S("lock.side", "jammed", new { friendly_name = "Side Door", code_format = (string)null }),
            HaFx.S("lock.gone", "unavailable", new { friendly_name = "Gone Door" }),
            HaFx.S("sensor.back_battery", "41.4", new { device_class = "battery" }),
            HaFx.S("sensor.back_aaa_voltage", "3", new { device_class = "voltage" }),
            HaFx.S("sensor.front_battery", "10", new { device_class = "battery" }),
            HaFx.S("sensor.side_level", "unknown")); }

        static JToken LockAnswer(string type)
        {
            switch (type)
            {
                case "get_states": return LockStates();
                case "config/area_registry/list": return HaFx.Areas();
                case "config/device_registry/list": return JArray.Parse("[{\"id\":\"dev_front\",\"area_id\":\"kitchen\"},{\"id\":\"dev_back\",\"area_id\":\"kitchen\"},{\"id\":\"dev_side\",\"area_id\":\"kitchen\"}]");
                case "config/entity_registry/list": return JArray.Parse("[{\"entity_id\":\"lock.front\",\"device_id\":\"dev_front\"},{\"entity_id\":\"sensor.front_battery\",\"device_id\":\"dev_front\"},"
                    + "{\"entity_id\":\"lock.back\",\"device_id\":\"dev_back\"},{\"entity_id\":\"sensor.back_battery\",\"device_id\":\"dev_back\"},{\"entity_id\":\"sensor.back_aaa_voltage\",\"device_id\":\"dev_back\"},"
                    + "{\"entity_id\":\"lock.side\",\"device_id\":\"dev_side\"},{\"entity_id\":\"sensor.side_level\",\"device_id\":\"dev_side\",\"original_device_class\":\"battery\"}]");
            }
            return HaFx.Answer(type);
        }

        sealed class LockPin : IActionPinVerifier
        {
            public string LastClient;
            public bool IsRequired { get { return true; } }
            public string Verify(string clientKey, string pin) { LastClient = clientKey; return string.IsNullOrEmpty(pin) ? "PIN required" : pin == "2468" ? null : "wrong PIN"; }
        }

        static Lock LockOf(Rig r, string eid) { return r.Ha.Model.GetLock(r.Id("ent:" + eid)); }

        static Lock MapLock(string state, object attrs = null)
        {
            var ha = HaSource.Create(new HaOptions { Url = "http://ha.local:8123", Token = "tok" });
            ha.Apply(new JArray(HaFx.S("lock.test", state, attrs)), new JArray(), new JArray(), new JArray(), null);
            return Assert.Single(ha.Model.Locks);
        }

        [Theory]
        [InlineData("locked", "locked", true)]
        [InlineData("unlocked", "unlocked", true)]
        [InlineData("locking", "locking", true)]
        [InlineData("unlocking", "unlocking", true)]
        [InlineData("open", "open", true)]
        [InlineData("opening", "opening", true)]
        [InlineData("jammed", "jammed", true)]
        [InlineData("unknown", "unknown", true)]
        [InlineData("something_new", "unknown", true)]
        [InlineData("unavailable", "unknown", false)]
        public void LockStatesAreMapped(string ha, string state, bool online)
        { var l = MapLock(ha); Assert.Equal(state, l.State); Assert.Equal(online, l.Online); }

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("^\\d{4}$", "number")]
        [InlineData("^\\d{4,6}$", "number")]
        [InlineData("^[0-9]+$", "number")]
        [InlineData("^(\\d{4}|\\d{6})$", "number")]
        [InlineData("^(?:\\d\\d)?\\d{4}$", "number")]
        [InlineData("^[A-Z0-9]+$", "text")]
        [InlineData("^\\w{4}$", "text")]
        [InlineData("^\\D+$", "text")]
        [InlineData(".*", "text")]
        public void LockCodeFormatIsReadFromTheRegex(string regex, string format)
        { Assert.Equal(format, MapLock("locked", new { code_format = regex }).CodeFormat); }

        [Fact]
        public async Task LocksAreMapped()
        {
            using (var r = await Rig.Start(null, LockAnswer))
            {
                Assert.Equal(4, r.Ha.Model.Locks.Count);
                var front = LockOf(r, "lock.front");
                Assert.Equal("Front Door", front.Name); Assert.Equal(r.Id("area:kitchen"), front.RoomId);
                Assert.Equal(88, front.Battery);   // the attribute wins over the battery sensor
                Assert.Equal("Keypad", front.ChangedBy); Assert.False(front.CanUnlock); Assert.False(front.NeedsPin);
                var back = LockOf(r, "lock.back");
                Assert.Equal(41, back.Battery); Assert.Null(back.ChangedBy);
                Assert.Null(LockOf(r, "lock.side").Battery);   // a battery sensor without a number
                Assert.Null(LockOf(r, "lock.gone").Battery); Assert.False(LockOf(r, "lock.gone").Online);
            }
            using (var r = await Rig.Start(o => { o.AllowUnlock = true; o.NeedsActionPin = () => true; }, LockAnswer))
            { Assert.True(LockOf(r, "lock.front").CanUnlock); Assert.True(LockOf(r, "lock.front").NeedsPin); }
        }

        [Fact]
        public async Task LockBatteryFollowsItsSensorAndLocksCanVanish()
        {
            using (var r = await Rig.Start(null, LockAnswer))
            {
                const string later = "2026-12-07T01:00:09+00:00";
                PushState(r, "sensor.back_battery", HaFx.S("sensor.back_battery", "12", new { device_class = "battery" }, later));
                Assert.True(await Until(() => LockOf(r, "lock.back").Battery == 12));
                PushState(r, "sensor.back_battery", JValue.CreateNull());
                Assert.True(await Until(() => LockOf(r, "lock.back").Battery == null));
                PushState(r, "lock.back", HaFx.S("lock.back", "locking", new { friendly_name = "Back Door" }, later));
                Assert.True(await Until(() => LockOf(r, "lock.back").State == "locking"));
                PushState(r, "lock.back", JValue.CreateNull());
                Assert.True(await Until(() => LockOf(r, "lock.back") == null));
            }
        }

        [Fact]
        public async Task LockCommandsCallServices()
        {
            using (var r = await Rig.Start(o => o.AllowUnlock = true, LockAnswer))
            {
                int id = r.Id("ent:lock.front");
                var c = await r.Cmd("{\"cmd\":\"lock.lock\",\"id\":" + id + "}");
                Assert.Equal("lock", (string)c["domain"]); Assert.Equal("lock", (string)c["service"]); Assert.Equal("lock.front", (string)c["target"]["entity_id"]); Assert.Empty((JObject)c["service_data"]);
                c = await r.Cmd("{\"cmd\":\"lock.lock\",\"id\":" + id + ",\"code\":\"1357\"}");
                Assert.Equal("1357", (string)c["service_data"]["code"]);
                c = await r.Cmd("{\"cmd\":\"lock.unlock\",\"id\":" + id + ",\"confirm\":true,\"code\":\"\"}");
                Assert.Equal("unlock", (string)c["service"]); Assert.Empty((JObject)c["service_data"]);
                c = await r.Cmd("{\"cmd\":\"lock.unlock\",\"id\":" + id + ",\"confirm\":true,\"code\":\"1357\"}");
                Assert.Equal("1357", (string)c["service_data"]["code"]);
                Assert.Equal("locked", LockOf(r, "lock.front").State);   // only Home Assistant changes the state
            }
        }

        [Fact]
        public async Task UnlockIsRefusedWhenNotAllowed()
        {
            using (var r = await Rig.Start(null, LockAnswer))
            {
                int id = r.Id("ent:lock.front"); string json = "{\"cmd\":\"lock.unlock\",\"id\":" + id + ",\"confirm\":true}";
                foreach (var d in new[] { r.D, new CommandDispatcher(r.Ha, allowUnlock: () => false), new CommandDispatcher(r.Ha, allowUnlock: () => true) })
                {   // the source refuses by itself, whatever the dispatcher was told
                    var res = await d.DispatchAsync(json);
                    Assert.False(res.Ok); Assert.Contains("unlocking from the panel is disabled (security.allowUnlock is false)", res.Error);
                }
                Assert.Empty(r.Sock.Calls);
                await r.Cmd("{\"cmd\":\"lock.lock\",\"id\":" + id + "}");   // locking is always allowed
            }
        }

        [Fact]
        public async Task UnlockNeedsConfirmAndPin()
        {
            using (var r = await Rig.Start(o => o.AllowUnlock = true, LockAnswer))
            {
                var pin = new LockPin(); var d = new CommandDispatcher(r.Ha, pin: pin, allowUnlock: () => true); string head = "{\"cmd\":\"lock.unlock\",\"id\":" + r.Id("ent:lock.front");
                Func<string, string, Task> bad = async (rest, part) => { var res = await d.DispatchAsync(head + rest, "client-a"); Assert.False(res.Ok, rest); Assert.Contains(part, res.Error); };
                await bad(",\"pin\":\"2468\"}", "requires confirmation");
                await bad(",\"confirm\":\"true\",\"pin\":\"2468\"}", "requires confirmation");
                Assert.Null(pin.LastClient);   // the PIN is not even looked at before that
                await bad(",\"confirm\":true}", "PIN required");
                await bad(",\"confirm\":true,\"pin\":\"9753\"}", "wrong PIN");
                Assert.Equal("client-a", pin.LastClient);
                Assert.Empty(r.Sock.Calls);
                var ok = await d.DispatchAsync(head + ",\"confirm\":true,\"pin\":\"2468\"}", "client-a");
                Assert.True(ok.Ok, ok.Error);
                var call = Assert.Single(r.Sock.Calls);
                Assert.Equal("unlock", (string)call["service"]); Assert.Empty((JObject)call["service_data"]);   // the PIN stays on the host
            }
        }

        [Fact]
        public async Task LockCommandsAreValidated()
        {
            using (var r = await Rig.Start(o => o.AllowUnlock = true, LockAnswer))
            {
                Func<string, string, Task> bad = async (json, part) => { var res = await r.D.DispatchAsync(json); Assert.False(res.Ok, json); Assert.Contains(part, res.Error); };
                await bad("{\"cmd\":\"lock.lock\"}", "invalid id");
                await bad("{\"cmd\":\"lock.lock\",\"id\":1}", "unknown lock");
                await bad("{\"cmd\":\"lock.unlock\",\"id\":1,\"confirm\":true}", "unknown lock");
                await bad("{\"cmd\":\"lock.lock\",\"id\":" + r.Id("ent:lock.front") + ",\"code\":\"" + new string('7', 33) + "\"}", "invalid code");
                Assert.Empty(r.Sock.Calls);
            }
            var home = new FakeHome(); home.Model.Upsert(new Lock { Id = 5, Name = "Shed" });
            var none = await new CommandDispatcher(home).DispatchAsync("{\"cmd\":\"lock.lock\",\"id\":5}");
            Assert.False(none.Ok); Assert.Contains("no locks", none.Error);
        }

        [Fact]
        public async Task LockCodeNeverLeaksIntoErrorsOrLogs()
        {
            using (var r = await Rig.Start(o => o.AllowUnlock = true, LockAnswer))
            {
                r.Sock.FailService = c => "Code " + (string)c["service_data"]["code"] + " is not valid";
                foreach (var cmd in new[] { "lock.lock", "lock.unlock" })
                {
                    var res = await r.D.DispatchAsync("{\"cmd\":\"" + cmd + "\",\"id\":" + r.Id("ent:lock.front") + ",\"confirm\":true,\"code\":\"86421\"}");
                    Assert.False(res.Ok); Assert.DoesNotContain("86421", res.Error); Assert.Contains("***", res.Error); Assert.Contains("is not valid", res.Error);
                }
                Assert.DoesNotContain(r.Logs, l => l.Contains("86421"));
            }
        }
    }
}
