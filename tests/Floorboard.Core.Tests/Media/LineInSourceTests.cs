using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Bus;
using Floorboard.Core.Ha;
using Floorboard.Core.Media;
using Floorboard.Core.Tests.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Media
{
    /// <summary>Line-in sources (STATE-BUS 1.16): a Sonos Port with a turntable is a source on the speakers, not a player. All entity ids and uids are invented.</summary>
    public class LineInSourceTests
    {
        const string Players = @"{""players"":[
            {""id"":""living"",""name"":""Living Room"",""kind"":""ha"",""entityId"":""media_player.living_room""},
            {""id"":""turntable"",""name"":""Turntable"",""kind"":""sonosLineIn"",""entityId"":""media_player.example_port"",""icon"":""turntable""}]}";
        const string Uid = "RINCON_000E58AAAAAA01400";

        static JToken Answer(JObject c, bool withUid = true)
        {
            string t = (string)c["type"];
            if (t == "config/entity_registry/get")
            {
                string e = (string)c["entity_id"];
                if (e == "media_player.example_port") return withUid ? new JObject { ["entity_id"] = e, ["platform"] = "sonos", ["unique_id"] = Uid } : new JObject { ["platform"] = "sonos", ["unique_id"] = "" };
                return new JObject { ["entity_id"] = e, ["platform"] = "sonos", ["unique_id"] = "RINCON_000E58BBBBBB01400" };
            }
            if (t == "media_player/browse_media") return new JObject { ["title"] = "Sonos", ["children"] = new JArray(new JObject { ["title"] = "Favorites", ["media_class"] = "directory", ["media_content_type"] = "favorites", ["media_content_id"] = "", ["can_expand"] = true, ["can_play"] = false }) };
            return JValue.CreateNull();
        }

        static PlayerHubHook Make(FakeLink link, string json = Players)
        {
            var hook = PlayerHubHook.Create(json, null, null, null, null, null, null, link);
            return hook;
        }

        static JObject St(string state, object attrs) { return HaFx.S("media_player.living_room", state, attrs); }

        [Fact]
        public void Source_entries_are_sources_and_not_players()
        {
            var file = PlayersConfig.LoadFile(Players);
            Assert.Equal(new[] { "living" }, file.Players.Select(p => p.Id).ToArray());
            var s = Assert.Single(file.Sources);
            Assert.Equal("turntable", s.Id); Assert.Equal("Turntable", s.Name); Assert.Equal("media_player.example_port", s.EntityId); Assert.Equal("turntable", s.Icon);
            // default icon, array form
            var arr = PlayersConfig.LoadFile(@"[{""id"":""t"",""kind"":""sonosLineIn"",""entityId"":""media_player.p""}]");
            Assert.Empty(arr.Players); Assert.Equal("turntable", arr.Sources[0].Icon); Assert.Equal("t", arr.Sources[0].Name);
            Assert.Throws<FormatException>(() => PlayersConfig.LoadFile(@"[{""id"":""t"",""kind"":""sonosLineIn"",""entityId"":""light.x""}]"));
            Assert.Throws<FormatException>(() => PlayersConfig.LoadFile(@"[{""kind"":""sonosLineIn"",""entityId"":""media_player.p""}]"));
        }

        [Fact]
        public void Hook_lists_the_source_in_the_snapshot_but_not_among_the_players()
        {
            var link = new FakeLink { Answer = c => Answer(c) };
            using (var hook = Make(link))
            {
                Assert.Equal(new[] { "living" }, hook.Hub.Players.Select(p => p.Id).ToArray());
                Assert.Equal(new[] { "media_player.example_port" }, hook.Sources.EntityIds.ToArray());
                var src = (JArray)JToken.Parse(hook.SourcesJson());
                Assert.Equal("turntable", (string)src[0]["id"]); Assert.Equal("lineIn", (string)src[0]["kind"]); Assert.Equal("turntable", (string)src[0]["icon"]);
                var snap = JObject.Parse(Wire.Snapshot(new HomeModel(), hook.SnapshotJson(), null, null, null, hook.SourcesJson()));
                Assert.Equal("turntable", (string)snap["sources"][0]["id"]);
                Assert.Equal("living", (string)snap["players"][0]["id"]); Assert.Single((JArray)snap["players"]);
                Assert.Empty((JArray)JObject.Parse(Wire.Snapshot(new HomeModel()))["sources"]);
            }
        }

        [Fact]
        public async Task Choosing_the_source_on_a_speaker_plays_the_ports_line_in_stream()
        {
            var link = new FakeLink { Answer = c => Answer(c) };
            using (var hook = Make(link))
            {
                hook.Start();
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.playSource"",""player"":""living"",""sourceId"":""turntable""}"));
                var play = link.Services.Single(c => (string)c["service"] == "play_media");
                Assert.Equal("media_player.living_room", (string)play["target"]["entity_id"]);
                Assert.Equal("music", (string)play["service_data"]["media_content_type"]);
                Assert.Equal("x-rincon-stream:" + Uid, (string)play["service_data"]["media_content_id"]);
                Assert.DoesNotContain(link.Services, c => (string)c["service"] == "join" || (string)c["service"] == "select_source");
            }
        }

        [Fact]
        public async Task Without_the_rincon_uid_the_speaker_joins_the_port_and_selects_line_in_on_it()
        {
            var link = new FakeLink { Answer = c => Answer(c, false) };
            using (var hook = Make(link))
            {
                hook.Start();
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.playSource"",""player"":""living"",""sourceId"":""turntable""}"));
                var s = link.Services;
                Assert.Equal(2, s.Count);
                Assert.Equal("join", (string)s[0]["service"]); Assert.Equal("media_player.example_port", (string)s[0]["target"]["entity_id"]);
                Assert.Equal("media_player.living_room", (string)s[0]["service_data"]["group_members"][0]);
                Assert.Equal("select_source", (string)s[1]["service"]); Assert.Equal("media_player.example_port", (string)s[1]["target"]["entity_id"]);
                Assert.Equal("Line-in", (string)s[1]["service_data"]["source"]);
            }
        }

        [Fact]
        public async Task On_the_ports_own_entity_it_only_selects_line_in()
        {
            var link = new FakeLink { Answer = c => Answer(c) };
            var json = @"{""players"":[{""id"":""port"",""name"":""Port"",""kind"":""ha"",""entityId"":""media_player.example_port""},
                {""id"":""turntable"",""name"":""Turntable"",""kind"":""sonosLineIn"",""entityId"":""media_player.example_port""}]}";
            using (var hook = Make(link, json))
            {
                hook.Start();
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.playSource"",""player"":""port"",""sourceId"":""turntable""}"));
                var one = Assert.Single(link.Services);
                Assert.Equal("select_source", (string)one["service"]); Assert.Equal("media_player.example_port", (string)one["target"]["entity_id"]); Assert.Equal("Line-in", (string)one["service_data"]["source"]);
            }
        }

        [Fact]
        public async Task The_speakers_browse_root_offers_the_source_and_playing_that_item_plays_it()
        {
            var link = new FakeLink { Answer = c => Answer(c) };
            using (var hook = Make(link))
            {
                hook.Start();
                var msgs = new List<JObject>(); hook.Hub.Message += m => msgs.Add(m);
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.browse"",""player"":""living"",""reqId"":""r1"",""path"":"""",""start"":0,""count"":50}"));
                var items = (JArray)msgs.Single(m => (string)m["type"] == "browse")["items"];
                Assert.Equal("Turntable", (string)items[0]["title"]); Assert.Equal("source", (string)items[0]["kind"]); Assert.Equal("turntable", (string)items[0]["icon"]); Assert.Equal("source:turntable", (string)items[0]["itemKey"]);
                Assert.Equal("Favorites", (string)items[1]["title"]);
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.play"",""player"":""living"",""reqId"":""r2"",""itemKey"":""source:turntable""}"));
                Assert.Equal("x-rincon-stream:" + Uid, (string)link.Services.Single(c => (string)c["service"] == "play_media")["service_data"]["media_content_id"]);
            }
        }

        [Fact]
        public async Task A_non_sonos_speaker_gets_no_source_and_cannot_play_it()
        {
            var link = new FakeLink { Answer = c => (string)c["type"] == "config/entity_registry/get" && (string)c["entity_id"] == "media_player.living_room" ? new JObject { ["platform"] = "linkplay", ["unique_id"] = "x" } : Answer(c) };
            using (var hook = Make(link))
            {
                hook.Start();
                var msgs = new List<JObject>(); hook.Hub.Message += m => msgs.Add(m);
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.browse"",""player"":""living"",""reqId"":""r1"",""path"":"""",""start"":0,""count"":50}"));
                Assert.DoesNotContain(((JArray)msgs.Single(m => (string)m["type"] == "browse")["items"]), i => (string)i["kind"] == "source");
                await hook.Hub.HandleAsync(JObject.Parse(@"{""cmd"":""player.playSource"",""player"":""living"",""sourceId"":""turntable""}"));
                Assert.Contains(msgs, m => (string)m["type"] == "error" && ((string)m["message"]).Contains("Sonos only"));
                Assert.Empty(link.Services);
            }
        }

        [Fact]
        public async Task A_speaker_playing_the_line_in_reads_as_the_source()
        {
            var link = new FakeLink { Answer = c => Answer(c) };
            using (var hook = Make(link))
            {
                hook.Start();
                await Task.Delay(100);   // the uid is read in the background
                var p = hook.Hub.Players.Single();
                link.Push("media_player.living_room", St("playing", new { friendly_name = "Living Room", source = "Line-in", media_title = "Line-in", media_content_id = "x-rincon-stream:" + Uid, media_duration = 200, supported_features = 32 | 16 }));
                p = hook.Hub.Players.Single();
                Assert.Equal("Turntable", p.Title); Assert.Equal("turntable", p.SourceId); Assert.Equal("turntable", p.SourceIcon); Assert.Equal("", p.Artist); Assert.Equal("", p.ArtUrl);
                Assert.Equal(0, p.DurationMs); Assert.False(p.CanNext); Assert.False(p.CanPrev); Assert.Equal("playing", p.State);
                Assert.Equal("turntable", (string)((JArray)JToken.Parse(hook.SnapshotJson()))[0]["sourceId"]);
                // back to normal music
                link.Push("media_player.living_room", St("playing", new { friendly_name = "Living Room", media_title = "Example Track", media_artist = "Example Artist", media_content_id = "x-sonos-spotify:abc", supported_features = 32 | 16 }));
                p = hook.Hub.Players.Single(); Assert.Equal("Example Track", p.Title); Assert.Equal("", p.SourceId); Assert.True(p.CanNext);
                // a speaker grouped to the Port that reports "Line-in" (no stream uri)
                link.Push("media_player.living_room", St("playing", new { friendly_name = "Living Room", source = "Line-in", group_members = new[] { "media_player.example_port", "media_player.living_room" } }));
                Assert.Equal("Turntable", hook.Hub.Players.Single().Title);
                // stopped is never a source
                link.Push("media_player.living_room", St("idle", new { source = "Line-in", media_content_id = "x-rincon-stream:" + Uid }));
                Assert.Equal("", hook.Hub.Players.Single().SourceId);
            }
        }

        [Fact]
        public async Task The_command_is_validated_before_it_reaches_a_player()
        {
            var link = new FakeLink { Answer = c => Answer(c) };
            using (var hook = Make(link))
            {
                hook.Start();
                var d = new CommandDispatcher(new FakeHome(), hook);
                Assert.True((await d.DispatchAsync(@"{""cmd"":""player.playSource"",""player"":""living"",""sourceId"":""turntable""}")).Ok);
                Assert.Contains("unknown source", (await d.DispatchAsync(@"{""cmd"":""player.playSource"",""player"":""living"",""sourceId"":""nope""}")).Error);
                Assert.Contains("unknown player", (await d.DispatchAsync(@"{""cmd"":""player.playSource"",""player"":""turntable"",""sourceId"":""turntable""}")).Error);   // a source is not a player
                Assert.Contains("sourceId", (await d.DispatchAsync(@"{""cmd"":""player.playSource"",""player"":""living""}")).Error);
                Assert.Contains("player", (await d.DispatchAsync(@"{""cmd"":""player.playSource"",""sourceId"":""turntable""}")).Error);
                Assert.Contains("no media players", (await new CommandDispatcher(new FakeHome()).DispatchAsync(@"{""cmd"":""player.playSource"",""player"":""a"",""sourceId"":""b""}")).Error);
                Assert.Single(link.Services);
            }
        }
    }
}
