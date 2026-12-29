using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Bus
{
    public class FoundationBusTests
    {
        sealed class FakePin : IActionPinVerifier
        {
            public bool Required;
            public string Expected = "1234";
            public bool IsRequired => Required;
            public string Verify(string clientKey, string pin)
            {
                if (!Required) return null;
                if (string.IsNullOrEmpty(pin)) return "PIN required";
                return pin == Expected ? null : "wrong PIN";
            }
        }

        sealed class FakeHome : IHomeControl
        {
            public HomeModel Model { get; } = new HomeModel();
            public List<int> Recalled = new List<int>();
            public Task SetLightLevelAsync(int id, double level01, CancellationToken ct) => Task.CompletedTask;
            public Task LightOnAsync(int id, CancellationToken ct) => Task.CompletedTask;
            public Task LightOffAsync(int id, CancellationToken ct) => Task.CompletedTask;
            public Task RecallSceneAsync(int id, CancellationToken ct) { Recalled.Add(id); return Task.CompletedTask; }
            public Task MediaPowerAsync(int id, bool on, CancellationToken ct) => Task.CompletedTask;
            public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct) => Task.CompletedTask;
            public Task SetVolumeAsync(int id, double volume01, CancellationToken ct) => Task.CompletedTask;
            public Task MuteAsync(int id, CancellationToken ct) => Task.CompletedTask;
            public Task UnmuteAsync(int id, CancellationToken ct) => Task.CompletedTask;
        }

        [Fact]
        public async Task UnlockSceneRequiresPermissionConfirmAndPin()
        {
            var home = new FakeHome();
            home.Model.Upsert(new Room { Id = 1, Name = "Entry" });
            home.Model.Upsert(new Scene { Id = 10, Name = "Unlock Front Door", Type = "Unlock", RoomId = 1 });
            bool allowUnlock = false;
            var pin = new FakePin { Required = true, Expected = "4321" };
            var d = new CommandDispatcher(home, pin: pin, allowUnlock: () => allowUnlock);

            // Disabled by default
            var r1 = await d.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":10,\"confirm\":true,\"pin\":\"4321\"}");
            Assert.False(r1.Ok);
            Assert.Contains("disabled", r1.Error);

            // Enabled, missing confirm
            allowUnlock = true;
            var r2 = await d.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":10,\"pin\":\"4321\"}");
            Assert.False(r2.Ok);
            Assert.Contains("confirmation", r2.Error);

            // Wrong PIN
            var r3 = await d.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":10,\"confirm\":true,\"pin\":\"0000\"}");
            Assert.False(r3.Ok);
            Assert.Equal("wrong PIN", r3.Error);

            // Valid confirm + PIN
            var r4 = await d.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":10,\"confirm\":true,\"pin\":\"4321\"}");
            Assert.True(r4.Ok);
            Assert.Equal(new[] { 10 }, home.Recalled);
        }

        [Fact]
        public async Task ConfirmSceneRequiresExplicitConfirm()
        {
            var home = new FakeHome();
            home.Model.Upsert(new Room { Id = 1, Name = "House" });
            home.Model.Upsert(new Scene { Id = 20, Name = "Goodnight", Type = "script", RoomId = 1, Confirm = true });
            var d = new CommandDispatcher(home);

            var r1 = await d.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":20}");
            Assert.False(r1.Ok);
            Assert.Contains("confirmation", r1.Error);

            var r2 = await d.DispatchAsync("{\"cmd\":\"scene.recall\",\"id\":20,\"confirm\":true}");
            Assert.True(r2.Ok);
            Assert.Equal(new[] { 20 }, home.Recalled);
        }

        [Fact]
        public async Task PinVerifyValidatesAgainstHostPin()
        {
            var home = new FakeHome();
            var pin = new FakePin { Required = true, Expected = "2468" };
            var d = new CommandDispatcher(home, pin: pin);

            var bad = await d.DispatchAsync("{\"cmd\":\"pin.verify\",\"reqId\":\"p1\",\"pin\":\"0000\"}");
            Assert.False(bad.Ok);
            Assert.Equal("wrong PIN", bad.Error);

            var ok = await d.DispatchAsync("{\"cmd\":\"pin.verify\",\"reqId\":\"p2\",\"pin\":\"2468\"}");
            Assert.True(ok.Ok);
            var j = JObject.Parse(ok.ReplyJson);
            Assert.Equal("pinResult", (string)j["type"]);
            Assert.Equal("p2", (string)j["reqId"]);
            Assert.True((bool)j["ok"]);
        }

        [Fact]
        public void HaSourceRefreshRemovesEntityWhenItStopsQualifying()
        {
            var ha = HaSource.Create(new HaOptions { Url = "http://ha.local:8123", Token = "tok" });
            var areas = new JArray(new JObject { ["area_id"] = "a1", ["name"] = "Hall" });
            var ents = new JArray(new JObject { ["entity_id"] = "binary_sensor.hall_door", ["area_id"] = "a1" });
            var st1 = new JArray(new JObject
            {
                ["entity_id"] = "binary_sensor.hall_door",
                ["state"] = "off",
                ["last_updated"] = "2026-01-01T00:00:00Z",
                ["attributes"] = new JObject { ["friendly_name"] = "Hall Door", ["device_class"] = "door" }
            });
            ha.Apply(st1, areas, new JArray(), ents, new JObject());
            Assert.Single(ha.Model.Sensors);

            // Simulate state_changed where device_class changes to connectivity (no longer a security sensor)
            var evMethod = typeof(HaSource).GetMethod("OnEvent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(evMethod);
            evMethod.Invoke(ha, new object[]
            {
                new JObject
                {
                    ["event"] = new JObject
                    {
                        ["event_type"] = "state_changed",
                        ["data"] = new JObject
                        {
                            ["entity_id"] = "binary_sensor.hall_door",
                            ["new_state"] = new JObject
                            {
                                ["entity_id"] = "binary_sensor.hall_door",
                                ["state"] = "on",
                                ["last_updated"] = "2026-01-01T00:01:00Z",
                                ["attributes"] = new JObject { ["friendly_name"] = "Hall Door", ["device_class"] = "connectivity" }
                            }
                        }
                    }
                }
            });
            Assert.Empty(ha.Model.Sensors);
        }
    }
}
