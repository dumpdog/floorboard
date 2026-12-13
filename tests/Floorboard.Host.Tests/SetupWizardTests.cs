using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Floorboard.Host;
using Floorboard.Host.Admin;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Host.Tests
{
    public class SetupWizardTests
    {
        private static HaSnapshot TwoFloorSnapshot()
        {
            var snap = new HaSnapshot
            {
                Version = "2026.5.2",
                LocationName = "Cedar Home",
                Floors =
                {
                    new HaFloorInfo { FloorId = "upstairs", Name = "Upstairs", Level = 1 },
                    new HaFloorInfo { FloorId = "ground", Name = "Ground Floor", Level = 0 },
                },
                AreaDetails =
                {
                    new HaAreaInfo { AreaId = "bedroom", Name = "Bedroom", FloorId = "upstairs" },
                    new HaAreaInfo { AreaId = "garage", Name = "Garage", FloorId = "" },
                    new HaAreaInfo { AreaId = "kitchen", Name = "Kitchen", FloorId = "ground" },
                    new HaAreaInfo { AreaId = "living_room", Name = "Living Room", FloorId = "ground" },
                    new HaAreaInfo { AreaId = "office", Name = "Office", FloorId = "upstairs" },
                },
                Areas = { "Bedroom", "Garage", "Kitchen", "Living Room", "Office" },
            };

            // Living Room: 4 lights (starter caps at 3), 1 climate, 1 sonos speaker, 1 androidtv, 1 remote, 1 plex
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.living_1", Domain = "light", Name = "Living Ceiling", Area = "Living Room", Platform = "hue", State = "on" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.living_2", Domain = "light", Name = "Living Lamp", Area = "Living Room", Platform = "hue", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.living_3", Domain = "light", Name = "Living Sconce", Area = "Living Room", Platform = "hue", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.living_4", Domain = "light", Name = "Living Accent", Area = "Living Room", Platform = "hue", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "climate.living", Domain = "climate", Name = "Living Thermostat", Area = "Living Room", Platform = "ecobee", State = "heat" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "media_player.living_sonos", Domain = "media_player", Name = "Living Room Sonos", Area = "Living Room", Platform = "sonos", State = "paused" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "media_player.living_shield", Domain = "media_player", Name = "Living Room Shield", Area = "Living Room", Platform = "androidtv_remote", State = "playing" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "remote.living_shield", Domain = "remote", Name = "Living Shield Remote", Area = "Living Room", Platform = "androidtv_remote", State = "on" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "media_player.plex_living_room_shield", Domain = "media_player", Name = "Plex (Living Room Shield)", Area = "", Platform = "plex", State = "idle" });

            // Kitchen: 1 light, 1 speaker without TV
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.kitchen_pendant", Domain = "light", Name = "Kitchen Pendant", Area = "Kitchen", Platform = "hue", State = "on" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "media_player.kitchen_wiim", Domain = "media_player", Name = "Kitchen Speaker", Area = "Kitchen", Platform = "linkplay", State = "idle" });

            // Upstairs Bedroom & Office
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.bedroom_lamp", Domain = "light", Name = "Bedroom Lamp", Area = "Bedroom", Platform = "hue", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "media_player.bedroom_tv", Domain = "media_player", Name = "Bedroom TV", Area = "Bedroom", Platform = "webostv", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.office_desk", Domain = "light", Name = "Office Desk", Area = "Office", Platform = "hue", State = "on" });

            // Garage (no floorId) + unassigned entity + excluded + alarm + disabled
            snap.Entities.Add(new HaEntityInfo { EntityId = "binary_sensor.garage_door", Domain = "binary_sensor", Name = "Garage Door", Area = "Garage", Platform = "zwave", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.porch_unassigned", Domain = "light", Name = "Porch Light", Area = "", Platform = "hue", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.debug_test", Domain = "light", Name = "Debug Light", Area = "Kitchen", Platform = "hue", State = "off" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "alarm_control_panel.home_alarm", Domain = "alarm_control_panel", Name = "Home Alarm", Area = "", Platform = "manual", State = "disarmed" });
            snap.Entities.Add(new HaEntityInfo { EntityId = "light.disabled_one", Domain = "light", Name = "Disabled", Area = "Kitchen", Platform = "hue", State = "unavailable", Disabled = true });

            return snap;
        }

        [Fact]
        public void SessionReportsConfiguredAndSetupNeededAccurately()
        {
            using (var t = new Rig())
            {
                // Fresh unconfigured host: setupNeeded = true, configured = false
                var s0 = t.Call("GET", "session").Json;
                Assert.False((bool)s0["configured"]);
                Assert.True((bool)s0["setupNeeded"]);
                Assert.Equal("plan", (string)s0["panel"]["homeMode"]);

                t.SignIn();
                // Existing configured home (token present, setupCompleted still false): setupNeeded = false!
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                var s1 = t.Call("GET", "session").Json;
                Assert.True((bool)s1["configured"]);
                Assert.False((bool)s1["setupNeeded"]);
                Assert.DoesNotContain(Rig.Sentinel, s1.ToString());
            }

            // Explicit setup/complete clears setupNeeded even without HA credentials
            using (var t = new Rig().SignIn())
            {
                Assert.True((bool)t.Call("GET", "session").Json["setupNeeded"]);
                var done = t.Call("POST", "setup/complete");
                Assert.Equal(200, done.Status);
                Assert.True((bool)done.Json["ok"]);
                Assert.True(t.Cfg.SetupCompleted);

                var s2 = t.Call("GET", "session").Json;
                Assert.False((bool)s2["configured"]);
                Assert.False((bool)s2["setupNeeded"]);

                // Persisted to config.json on disk
                var reloaded = Config.Load(t.Dir, _ => { });
                Assert.True(reloaded.SetupCompleted);
            }
        }

        [Fact]
        public void PanelHomeModeLoadsValidatesAndUpdatesLiveWithoutRestart()
        {
            using (var t = new Rig().SignIn())
            {
                var r = t.Call("PUT", "config", new { panel = new { homeMode = "ROOMS" } });
                Assert.Equal(200, r.Status);
                Assert.False((bool)r.Json["restartNeeded"]);
                Assert.Equal("rooms", t.Cfg.PanelHomeMode);
                Assert.Equal("rooms", (string)r.Json["config"]["panel"]["homeMode"]);
                Assert.Equal("rooms", (string)t.Call("GET", "session").Json["panel"]["homeMode"]);
                Assert.Single(t.PanelChanged);

                var loaded = Config.Load(t.Dir, _ => { });
                Assert.Equal("rooms", loaded.PanelHomeMode);

                var bad = t.Call("PUT", "config", new { panel = new { homeMode = "grid" } });
                Assert.Equal(422, bad.Status);
                Assert.Contains("panel.homeMode must be \"plan\" or \"rooms\"", ((JArray)bad.Json["errors"]).Select(x => (string)x));
            }
        }

        [Fact]
        public void SetupConnectHaTestsSavesCachesAndLiveReloads()
        {
            using (var t = new Rig().SignIn())
            {
                int reloads = 0;
                t.Ctx.Reload = () => { reloads++; return Task.CompletedTask; };
                t.Snapshot = TwoFloorSnapshot();

                // Bad token / connection error returns ok:false without saving credentials or reloading
                t.HaFail = o => new FloorboardException("invalid auth for " + o.Token);
                var fail = t.Call("POST", "setup/connect-ha", new { url = "http://ha.example:8123", token = Rig.Sentinel });
                Assert.Equal(200, fail.Status);
                Assert.False((bool)fail.Json["ok"]);
                Assert.DoesNotContain(Rig.Sentinel, fail.Text);
                Assert.Contains("<secret>", (string)fail.Json["error"]);
                Assert.Equal(0, reloads);
                Assert.False(File.Exists(t.Cfg.HaTokenFile));

                // Bad URL is rejected with 422
                Assert.Equal(422, t.Call("POST", "setup/connect-ha", new { url = "not-a-url", token = Rig.Sentinel }).Status);

                // Good connection saves token + config, caches snapshot, triggers reload
                t.HaFail = _ => null;
                t.HaCalls.Clear();
                var ok = t.Call("POST", "setup/connect-ha", new { url = "http://ha.example:8123/", token = Rig.Sentinel });
                Assert.Equal(200, ok.Status);
                Assert.True((bool)ok.Json["ok"]);
                Assert.True((bool)ok.Json["reloaded"]);
                Assert.False((bool)ok.Json["restartNeeded"]);
                Assert.Equal("2026.5.2", (string)ok.Json["version"]);
                Assert.Equal("Cedar Home", (string)ok.Json["location"]);
                Assert.Equal(2, (int)ok.Json["floors"]);
                Assert.Equal(5, (int)ok.Json["areas"]);
                Assert.Equal(1, (int)ok.Json["alarms"]);
                Assert.Equal(1, (int)ok.Json["sensors"]);
                Assert.Equal(1, reloads);
                Assert.Equal("http://ha.example:8123", t.Cfg.HaUrl);
                Assert.Equal(Rig.Sentinel, Config.ReadSecret(t.Cfg.HaTokenFile));
                Assert.DoesNotContain(Rig.Sentinel, ok.Text);

                // Immediately following discover/setup uses the cached snapshot (no extra HaFetch call!)
                Assert.Single(t.HaCalls);
                var disc = t.Call("GET", "discover/setup");
                Assert.Equal(200, disc.Status);
                Assert.Single(t.HaCalls);

                // ?refresh=1 forces a fresh fetch
                var disc2 = t.Call("GET", "discover/setup?refresh=1");
                Assert.Equal(200, disc2.Status);
                Assert.Equal(2, t.HaCalls.Count);
            }
        }

        [Fact]
        public void DiscoverSetupReturnsFloorsAreasEntitiesAndSpeakerTvSuggestions()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = TwoFloorSnapshot();
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                t.Call("PUT", "config", new { ha = new { exclude = new[] { "light.*_test" } } });

                var r = t.Call("GET", "discover/setup");
                Assert.Equal(200, r.Status);
                var j = r.Json;

                Assert.Equal("2026.5.2", (string)j["version"]);
                Assert.Equal("Cedar Home", (string)j["location"]);
                Assert.True((bool)j["hasAlarm"]);
                Assert.True((bool)j["isSamplePlan"]);

                var floors = (JArray)j["floors"];
                Assert.Equal(2, floors.Count);
                Assert.Contains(floors, f => (string)f["id"] == "ground" && (int)f["level"] == 0);
                Assert.Contains(floors, f => (string)f["id"] == "upstairs" && (int)f["level"] == 1);

                var areas = ((JArray)j["areas"]).ToDictionary(a => (string)a["name"]);
                Assert.Equal(5, areas.Count);
                Assert.Equal("ground", (string)areas["Living Room"]["floorId"]);
                Assert.Equal(4, (int)areas["Living Room"]["lights"]);
                Assert.Equal(1, (int)areas["Living Room"]["thermostats"]);
                Assert.Equal(2, (int)areas["Living Room"]["media"]); // sonos + shield (plex has empty area)
                // Kitchen has 1 active light (debug_test is excluded, disabled_one is disabled)
                Assert.Equal(1, (int)areas["Kitchen"]["lights"]);
                Assert.Equal(1, (int)areas["Garage"]["sensors"]);

                // Unassigned: porch_unassigned + home_alarm + plex_living_room_shield = 3
                Assert.Equal(3, (int)j["unassignedCount"]);

                // Entities include excluded flag for click-to-exclude UI (disabled omitted)
                var entities = ((JArray)j["entities"]).ToDictionary(e => (string)e["entityId"]);
                Assert.True((bool)entities["light.debug_test"]["excluded"]);
                Assert.False((bool)entities["light.kitchen_pendant"]["excluded"]);
                Assert.DoesNotContain("light.disabled_one", entities.Keys);

                // Speakers classification & suggestedTv matching
                var speakers = ((JArray)j["speakers"]).ToDictionary(s => (string)s["entityId"]);
                Assert.Equal("speaker", (string)speakers["media_player.living_sonos"]["kind"]);
                Assert.Equal("tv", (string)speakers["media_player.living_shield"]["kind"]);
                Assert.Equal("media_app", (string)speakers["media_player.plex_living_room_shield"]["kind"]);
                Assert.Equal("speaker", (string)speakers["media_player.kitchen_wiim"]["kind"]);
                Assert.Equal("tv", (string)speakers["media_player.bedroom_tv"]["kind"]);

                var livingTv = speakers["media_player.living_sonos"]["suggestedTv"];
                Assert.NotNull(livingTv);
                var appEnts = ((JArray)livingTv["appEntities"]).Select(x => (string)x).ToList();
                var mediaEnts = ((JArray)livingTv["mediaEntities"]).Select(x => (string)x).ToList();
                Assert.Contains("media_player.living_shield", appEnts);
                Assert.Contains("remote.living_shield", appEnts);
                Assert.Contains("media_player.plex_living_room_shield", mediaEnts);

                // Kitchen speaker has no companion TV/media_app
                Assert.Null(speakers["media_player.kitchen_wiim"]["suggestedTv"]);
            }
        }

        [Fact]
        public void StarterPlanGeneratesMultiFloorSvgsPlacesDevicesAndReplacesSample()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = TwoFloorSnapshot();
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });

                Assert.True(FloorplanStarter.IsSamplePlan(t.Fp));

                var r = t.Call("POST", "floorplans/starter", new { replaceSample = true });
                Assert.Equal(200, r.Status);
                var j = r.Json;
                Assert.True((bool)j["ok"]);
                Assert.Equal(2, ((JArray)j["floors"]).Count);
                Assert.Equal(5, (int)j["rooms"]);
                Assert.True((int)j["devices"] >= 7);
                Assert.Single(t.FpChanged);

                // Sample plan replaced and deleted
                Assert.False(FloorplanStarter.IsSamplePlan(t.Fp));
                Assert.Null(t.Fp.Resolve("sample-house.svg"));

                // Floorplan.json is valid and sorted by level ascending (ground=0, upstairs=1)
                var fpJson = Encoding.UTF8.GetString(t.Fp.Read("floorplan.json"));
                Assert.Null(FloorplanStore.ValidateJson(fpJson));
                var fp = JObject.Parse(fpJson);
                var floors = (JArray)fp["floors"];
                Assert.Equal("ground", (string)floors[0]["id"]);
                Assert.Equal(0, (int)floors[0]["level"]);
                Assert.Equal("upstairs", (string)floors[1]["id"]);
                Assert.Equal(1, (int)floors[1]["level"]);

                // Garage (no floorId) went onto the level-0 floor ("ground")
                var rooms = (JArray)fp["rooms"];
                Assert.Contains(rooms, rm => (string)rm["roomName"] == "Garage" && (string)rm["floorId"] == "ground");
                Assert.Contains(rooms, rm => (string)rm["roomName"] == "Bedroom" && (string)rm["floorId"] == "upstairs");

                // Living Room capped at 3 lights + 1 thermostat + 1 media (sonos preferred over shield)
                var devices = (JArray)fp["devices"];
                Assert.Equal(3, devices.Count(d => (string)d["kind"] == "light" && (string)d["floorId"] == "ground" && ((string)d["name"]).StartsWith("Living")));
                Assert.Contains(devices, d => (string)d["kind"] == "thermostat" && (string)d["name"] == "Living Thermostat");
                Assert.Contains(devices, d => (string)d["kind"] == "media" && (string)d["name"] == "Living Room Sonos");

                // Both SVGs exist, parse as valid SVG with viewBox, rooms, walls (stroke-linecap="butt"), and labels
                foreach (var file in new[] { "ground.svg", "upstairs.svg" })
                {
                    var svgText = Encoding.UTF8.GetString(t.Fp.Read(file));
                    var san = SvgSanitizer.Sanitize(svgText);
                    Assert.True(san.Ok);
                    var doc = XDocument.Parse(svgText);
                    Assert.Equal("0 0 1000 640", doc.Root.Attribute("viewBox").Value);
                    var walls = doc.Root.Descendants().Single(el => el.Attribute("id")?.Value == "walls");
                    Assert.Equal("butt", walls.Attribute("stroke-linecap")?.Value);
                    Assert.Contains(doc.Root.Descendants(), el => el.Name.LocalName == "rect" && el.Attribute("class")?.Value == "room");
                }
            }
        }

        [Fact]
        public void StarterPlanFallsBackToMainFloorWhenHaHasNoFloors()
        {
            using (var t = new Rig().SignIn())
            {
                var snap = new HaSnapshot { Version = "2026.5.2", Areas = { "Kitchen", "Living Room", "Empty Closet" } };
                snap.Entities.Add(new HaEntityInfo { EntityId = "light.kitchen", Domain = "light", Name = "Kitchen Light", Area = "Kitchen", State = "on" });
                snap.Entities.Add(new HaEntityInfo { EntityId = "light.living", Domain = "light", Name = "Living Lamp", Area = "Living Room", State = "off" });
                t.Snapshot = snap;
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });

                var r = t.Call("POST", "floorplans/starter");
                Assert.Equal(200, r.Status);
                var floors = (JArray)r.Json["floors"];
                Assert.Single(floors);
                Assert.Equal("ground", (string)floors[0]["id"]);
                Assert.Equal("Main Floor", (string)floors[0]["name"]);
                Assert.Equal(2, (int)r.Json["rooms"]); // Only areas with mapped entities
                Assert.Equal(2, (int)r.Json["devices"]);
            }
        }

        [Fact]
        public void MatchSvgSanitizesMatchesRoomsAndReplacesSampleOnFirstUpload()
        {
            using (var t = new Rig().SignIn())
            {
                t.Snapshot = TwoFloorSnapshot();
                t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });

                string customSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 800 500\">"
                    + "<script>alert(1)</script>"
                    + "<g id=\"walls\"><line x1=\"0\" y1=\"0\" x2=\"800\" y2=\"0\"/></g>"
                    + "<rect id=\"room-living-room\" x=\"10\" y=\"10\" width=\"300\" height=\"200\"/>"
                    + "<polygon id=\"room_kitchen\" points=\"310,10 600,10 600,210 310,210\"/>"
                    + "<g id=\"Garage\"><rect x=\"10\" y=\"210\" width=\"200\" height=\"200\"/></g>"
                    + "</svg>";

                var r = t.Call("POST", "floorplans/match-svg", new
                {
                    name = "ground.svg",
                    svg = customSvg,
                    floorId = "ground",
                    floorName = "Ground Floor",
                    level = 0,
                    shortLabel = "G",
                    replaceSample = true,
                });

                Assert.Equal(200, r.Status);
                var j = r.Json;
                Assert.True((bool)j["ok"]);
                Assert.Equal("ground", (string)j["floorId"]);
                Assert.Equal("ground.svg", (string)j["file"]);
                Assert.Equal("0 0 800 500", (string)j["viewBox"]);

                var matched = ((JArray)j["matchedRooms"]).ToDictionary(x => (string)x["roomName"], x => (string)x["svgId"]);
                Assert.Equal("room-living-room", matched["Living Room"]);
                Assert.Equal("room_kitchen", matched["Kitchen"]);
                Assert.Equal("Garage", matched["Garage"]);

                var unmatched = ((JArray)j["unmatchedAreas"]).Select(x => (string)x).ToList();
                Assert.Contains("Bedroom", unmatched);
                Assert.Contains("Office", unmatched);

                Assert.False(FloorplanStarter.IsSamplePlan(t.Fp));
                Assert.Null(t.Fp.Resolve("sample-house.svg"));
                Assert.DoesNotContain("script", Encoding.UTF8.GetString(t.Fp.Read("ground.svg")));

                // Uploading a second floor preserves the first floor
                string upperSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 800 500\"><rect id=\"room-bedroom\" x=\"10\" y=\"10\" width=\"300\" height=\"200\"/></svg>";
                var r2 = t.Call("POST", "floorplans/match-svg", new
                {
                    name = "upstairs.svg",
                    svg = upperSvg,
                    floorId = "upstairs",
                    floorName = "Upstairs",
                    level = 1,
                    shortLabel = "2F",
                    replaceSample = true,
                });
                Assert.Equal(200, r2.Status);
                var fp = JObject.Parse(Encoding.UTF8.GetString(t.Fp.Read("floorplan.json")));
                Assert.Equal(2, ((JArray)fp["floors"]).Count);
                Assert.Contains((JArray)fp["rooms"], rm => (string)rm["roomName"] == "Living Room" && (string)rm["floorId"] == "ground");
                Assert.Contains((JArray)fp["rooms"], rm => (string)rm["roomName"] == "Bedroom" && (string)rm["floorId"] == "upstairs");
            }
        }

        [Fact]
        public void PutConfigSecretAndPlayersTriggerLiveReloadWithoutRestartNeeded()
        {
            using (var t = new Rig().SignIn())
            {
                int reloads = 0;
                t.Ctx.Reload = () => { reloads++; return Task.CompletedTask; };

                var cfg = t.Call("PUT", "config", new { ha = new { url = "http://ha-live.example:8123" } });
                Assert.Equal(200, cfg.Status);
                Assert.True((bool)cfg.Json["reloaded"]);
                Assert.False((bool)cfg.Json["restartNeeded"]);
                Assert.False(t.Api.RestartNeeded);
                Assert.Equal("http://ha-live.example:8123", (string)cfg.Json["running"]["haUrl"]);
                Assert.Equal(1, reloads);

                var sec = t.Call("PUT", "secret/ha-token", new { value = Rig.Sentinel });
                Assert.Equal(200, sec.Status);
                Assert.True((bool)sec.Json["reloaded"]);
                Assert.False((bool)sec.Json["restartNeeded"]);
                Assert.False(t.Api.RestartNeeded);
                Assert.Equal(2, reloads);

                var pls = t.Call("PUT", "players", new { players = new[] { new { id = "den", kind = "ha", entityId = "media_player.den" } } });
                Assert.Equal(200, pls.Status);
                Assert.True((bool)pls.Json["reloaded"]);
                Assert.False((bool)pls.Json["restartNeeded"]);
                Assert.False(t.Api.RestartNeeded);
                Assert.Equal(3, reloads);
            }
        }

        [Fact]
        public async Task HostRuntimeHotReloadTransitionsFromEmptySourceToConfiguredSource()
        {
            string dir = Path.Combine(Path.GetTempPath(), "fb-rt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var cfg = Config.Load(dir, _ => { });
                var fps = new FloorplanStore(cfg.FloorplansDir); fps.Init();
                var runtime = new HostRuntime(dir, cfg, fps, 9099, _ => { });
                using var cts = new CancellationTokenSource();
                using var bus = new PanelBus(runtime.Source.Engine, null, runtime.Players, fps, runtime.Source.Climate)
                {
                    FrameDelayMs = 0,
                    PanelDefaults = () => runtime.PanelDefaultsJson(),
                    HostState = () => runtime.HostStateJson(),
                };
                runtime.AttachBus(bus);
                bus.Start();
                runtime.Start(cts.Token);

                Assert.False(runtime.IsConfigured);
                Assert.IsType<EmptySource>(runtime.Source);
                Assert.False((bool)JObject.Parse(bus.SnapshotJson())["hostState"]["configured"]);

                // Save HA token + panel.homeMode on disk and hot-reload
                var secrets = new SecretStore(runtime.Config);
                Assert.Null(secrets.SetToken("ha-token", Rig.Sentinel));
                ConfigEditor.Save(dir, new ConfigEdit { Source = "ha", HaUrl = "http://127.0.0.1:1", PanelHomeMode = "rooms" });

                await runtime.ReloadAsync(cts.Token);

                Assert.True(runtime.IsConfigured);
                Assert.IsType<HaWiring>(runtime.Source);
                Assert.Equal(9099, runtime.Config.Port); // CLI port override preserved
                Assert.Equal("rooms", runtime.Config.PanelHomeMode);
                var snap = JObject.Parse(bus.SnapshotJson());
                Assert.True((bool)snap["hostState"]["configured"]);
                Assert.Equal("rooms", (string)snap["panelDefaults"]["homeMode"]);

                cts.Cancel();
                await runtime.StopAsync(2000);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
    }
}
