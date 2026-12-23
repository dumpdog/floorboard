using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Ha;
using Floorboard.Core.Media;
using Floorboard.Core.Tests.Ha;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Media
{
    /// <summary>A scripted Home Assistant session for HaMediaPlayer tests: records every command, answers browse/search from fixtures.</summary>
    sealed class FakeLink : IHaLink
    {
        public bool IsUp { get; set; } = true;
        public List<JObject> Cmds = new List<JObject>();
        public List<string> Fetched = new List<string>();
        public Func<JObject, JToken> Answer = c => JValue.CreateNull();
        public Dictionary<string, Action<JObject>> Watchers = new Dictionary<string, Action<JObject>>();
        public List<Tuple<System.Text.RegularExpressions.Regex, Action<string, JObject>>> PatternWatchers = new List<Tuple<System.Text.RegularExpressions.Regex, Action<string, JObject>>>();
        public Dictionary<string, JObject> Cache = new Dictionary<string, JObject>(StringComparer.Ordinal);
        public event Action Connected { add { } remove { } } public event Action Disconnected;
        public void Start() { } public void Stop() { }
        public void Drop() { var d = Disconnected; if (d != null) d(); }
        public IDisposable Watch(string e, Action<JObject> cb) { Watchers[e] = cb; return new D(() => Watchers.Remove(e)); }
        public IDisposable WatchPattern(string pattern, Action<string, JObject> cb)
        {
            var rx = HaLink.CompileGlob(pattern);
            var entry = Tuple.Create(rx, cb);
            PatternWatchers.Add(entry);
            if (IsUp) foreach (var kv in Cache.ToList()) if (rx.IsMatch(kv.Key)) cb(kv.Key, kv.Value);
            return new D(() => PatternWatchers.Remove(entry));
        }
        sealed class D : IDisposable { Action a; public D(Action a) { this.a = a; } public void Dispose() { a(); } }
        public void Push(string e, JObject st)
        {
            if (st == null) Cache.Remove(e); else Cache[e] = st;
            Action<JObject> cb;
            if (Watchers.TryGetValue(e, out cb)) cb(st);
            foreach (var pw in PatternWatchers.ToList()) if (pw.Item1.IsMatch(e)) pw.Item2(e, st);
        }
        public Task<JToken> CallAsync(JObject cmd, CancellationToken ct) { lock (Cmds) Cmds.Add((JObject)cmd.DeepClone()); return Task.FromResult(Answer(cmd)); }
        public Task<MediaHttpResult> FetchAsync(string u, int t, CancellationToken ct) { Fetched.Add(u); return Task.FromResult(new MediaHttpResult { Status = 200, Bytes = new byte[] { 1, 2, 3 }, ContentType = "image/jpeg" }); }
        public List<JObject> Services { get { lock (Cmds) return Cmds.Where(c => (string)c["type"] == "call_service").ToList(); } }
        public JObject Last { get { return Services.Last(); } }
    }

    public class HaPlayerTests
    {
        static JObject Fx(string n) { return JObject.Parse(MFx.Read(n)); }

        sealed class Rig
        {
            public FakeLink Link = new FakeLink(); public HaMediaPlayer P; public List<PlayerDelta> Deltas = new List<PlayerDelta>(); public List<JObject> Msgs = new List<JObject>(); public long Clock = 1800000000000;
            public Rig(string entity = "media_player.kitchen_sonos")
            {
                Link.Answer = Answer;
                P = new HaMediaPlayer(new PlayerConfig { Id = "sonos-kitchen", Name = "Kitchen", Kind = "ha", EntityId = entity }, Link, null, () => Clock);
                P.Changed += d => { lock (Deltas) Deltas.AddRange(d); };
                P.Message += m => Msgs.Add(m);
                P.Start();
            }
            public JToken Answer(JObject c)
            {
                string t = (string)c["type"], ty = (string)c["media_content_type"];
                if (t == "media_player/browse_media")
                {
                    if (ty == null) return Fx("ha-browse-root.json");
                    if (ty == "favorites") return Fx("ha-browse-favorites.json");
                    if (ty == "plex") return Fx("ha-browse-plex.json");
                    if (ty == "library") return Fx("ha-browse-plex-library.json");
                    if (ty == "playlists") return Fx("ha-browse-plex-playlists.json");
                    if (ty == "artist") return Fx("ha-browse-plex-artist.json");
                    if (ty == "album") return Fx("ha-browse-plex-album.json");
                    if (ty == "favorites_folder") return Fx("ha-browse-favorites-folder.json");
                }
                if (t == "media_player/search_media") return new JObject { ["result"] = Fx("ha-browse-plex-album.json")["children"] };
                return JValue.CreateNull();
            }
            public List<PlayerDelta> Take() { Thread.Sleep(60); lock (Deltas) { var l = Deltas.ToList(); Deltas.Clear(); return l; } }
            public static JObject St(string state, object attrs, string updated = "2026-12-07T01:00:00+00:00") { return HaFx.S("media_player.x", state, attrs, updated); }
        }

        // ------------------------------------------------------------------ state
        [Fact]
        public void Paused_sonos_state_maps_to_player_state_and_art_url_has_no_secrets()
        {
            var r = new Rig(); r.Link.Push("media_player.kitchen_sonos", Fx("ha-state-sonos-paused.json"));
            var s = r.P.State;
            Assert.True(s.Online); Assert.Equal("paused", s.State); Assert.Equal("ha", s.Kind);
            Assert.Equal("Example Track - Remix", s.Title); Assert.Equal("Example Artist", s.Artist); Assert.Equal("Example Album (Remixes)", s.Album);
            Assert.Equal(296000, s.DurationMs); Assert.Equal(0, s.PositionMs); Assert.Equal(0.17, s.Volume.Value, 3);
            Assert.False(s.Shuffle); Assert.Equal("off", s.Repeat); Assert.True(s.CanNext && s.CanPrev);
            Assert.Matches("^/api/art/sonos-kitchen/[0-9a-f]{20}$", s.ArtUrl);
            var json = s.ToJson().ToString().ToLowerInvariant();
            Assert.DoesNotContain("api/media_player_proxy", json); Assert.DoesNotContain("token", json);
        }

        [Fact]
        public void State_values_map_playing_idle_off_unavailable_and_modes()
        {
            var r = new Rig(); string e = "media_player.kitchen_sonos";
            r.Link.Push(e, Rig.St("playing", new { friendly_name = "K", media_title = "T", media_artist = "A", media_duration = 200.5, media_position = 10, media_position_updated_at = "2026-12-07T01:00:00+00:00", volume_level = 0.5, is_volume_muted = false, shuffle = true, repeat = "all", supported_features = 32 | 16 | 2 | 4 | 32768 | 262144 }));
            var s = r.P.State;
            Assert.Equal("playing", s.State); Assert.Equal(200500, s.DurationMs); Assert.True(s.Shuffle); Assert.Equal("all", s.Repeat); Assert.True(s.CanNext && s.CanPrev);
            r.Link.Push(e, Rig.St("playing", new { media_title = "T", volume_level = 0.5, is_volume_muted = true, supported_features = 4 }));
            Assert.Equal(0, r.P.State.Volume.Value); Assert.False(r.P.State.CanNext);
            r.Link.Push(e, Rig.St("idle", new { supported_features = 0 }));
            Assert.Equal("stopped", r.P.State.State); Assert.True(r.P.State.Online);
            r.Link.Push(e, Rig.St("off", new { media_title = "stale" }));
            Assert.Equal("stopped", r.P.State.State); Assert.Equal("", r.P.State.Title); Assert.True(r.P.State.Online);
            r.Link.Push(e, Rig.St("unavailable", new { }));
            Assert.False(r.P.State.Online); Assert.Equal("stopped", r.P.State.State); Assert.Null(r.P.State.Volume);
            r.Link.Push(e, Rig.St("buffering", new { media_title = "B" })); Assert.Equal("playing", r.P.State.State); Assert.True(r.P.State.Online);
            r.Link.Push(e, null); Assert.False(r.P.State.Online);
        }

        [Fact]
        public void Line_in_state_has_title_no_art_and_playing()
        {
            var r = new Rig("media_player.living_room_sonos"); r.Link.Push("media_player.living_room_sonos", Fx("ha-state-sonos-linein.json"));
            var s = r.P.State; Assert.Equal("playing", s.State); Assert.Equal("TV", s.Title); Assert.Equal("", s.ArtUrl); Assert.Equal(0, s.DurationMs);
        }

        [Fact]
        public void Position_is_taken_from_media_position_and_only_re_sent_on_real_change()
        {
            var r = new Rig(); string e = "media_player.kitchen_sonos";
            DateTimeOffset t0 = DateTimeOffset.FromUnixTimeMilliseconds(r.Clock - 4000);
            r.Link.Push(e, Rig.St("playing", new { media_title = "T", media_duration = 300, media_position = 30, media_position_updated_at = t0.ToString("o"), supported_features = 0 }));
            var s = r.P.State; Assert.Equal(30000, s.PositionMs); Assert.Equal(r.Clock - 4000, s.PositionAt);
            r.Take();
            r.Clock += 3000;   // volume change only: position unchanged, no position deltas
            r.Link.Push(e, Rig.St("playing", new { media_title = "T", media_duration = 300, media_position = 30, media_position_updated_at = t0.ToString("o"), volume_level = 0.4, supported_features = 4 }));
            var d = r.Take(); Assert.Contains(d, x => x.Prop == "volume"); Assert.DoesNotContain(d, x => x.Prop == "positionMs");
            // a seek: position far from the prediction
            r.Link.Push(e, Rig.St("playing", new { media_title = "T", media_duration = 300, media_position = 200, media_position_updated_at = DateTimeOffset.FromUnixTimeMilliseconds(r.Clock).ToString("o"), volume_level = 0.4, supported_features = 4 }));
            d = r.Take(); Assert.Contains(d, x => x.Prop == "positionMs" && (long)x.Value == 200000);
        }

        [Fact]
        public void Changes_arrive_as_deltas_and_a_dropped_session_goes_offline()
        {
            var r = new Rig(); string e = "media_player.kitchen_sonos";
            r.Link.Push(e, Rig.St("playing", new { media_title = "One", supported_features = 0 })); r.Take();
            r.Link.Push(e, Rig.St("playing", new { media_title = "Two", supported_features = 0 }));
            var d = r.Take(); Assert.Contains(d, x => x.Prop == "title" && (string)x.Value == "Two"); Assert.DoesNotContain(d, x => x.Prop == "state");
            r.Link.Drop(); d = r.Take();
            Assert.Contains(d, x => x.Prop == "online" && (bool)x.Value == false); Assert.False(r.P.State.Online);
        }

        // ------------------------------------------------------------------ commands
        [Theory]
        [InlineData("play", "media_play"), InlineData("pause", "media_pause"), InlineData("stop", "media_stop"), InlineData("next", "media_next_track"), InlineData("prev", "media_previous_track")]
        public async Task Transport_calls_the_media_player_service(string action, string service)
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"sonos-kitchen\",\"action\":\"" + action + "\"}"), CancellationToken.None);
            var c = r.Link.Last; Assert.Equal("media_player", (string)c["domain"]); Assert.Equal(service, (string)c["service"]); Assert.Equal("media_player.kitchen_sonos", (string)c["target"]["entity_id"]);
        }

        [Fact]
        public async Task PlayPause_follows_the_state_and_seek_is_in_seconds()
        {
            var r = new Rig(); string e = "media_player.kitchen_sonos";
            r.Link.Push(e, Rig.St("playing", new { media_title = "T" }));
            await r.P.TransportAsync("playPause", 0, CancellationToken.None); Assert.Equal("media_pause", (string)r.Link.Last["service"]);
            r.Link.Push(e, Rig.St("paused", new { media_title = "T" }));
            await r.P.TransportAsync("playPause", 0, CancellationToken.None); Assert.Equal("media_play", (string)r.Link.Last["service"]);
            await r.P.TransportAsync("seek", 61500, CancellationToken.None); Assert.Equal("media_seek", (string)r.Link.Last["service"]); Assert.Equal(61.5, (double)r.Link.Last["service_data"]["seek_position"], 3);
        }

        [Fact]
        public async Task Mode_and_volume_commands()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.mode\",\"player\":\"p\",\"shuffle\":true,\"repeat\":\"one\"}"), CancellationToken.None);
            var sv = r.Link.Services; Assert.Equal("shuffle_set", (string)sv[0]["service"]); Assert.True((bool)sv[0]["service_data"]["shuffle"]); Assert.Equal("repeat_set", (string)sv[1]["service"]); Assert.Equal("one", (string)sv[1]["service_data"]["repeat"]);
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.volume\",\"player\":\"p\",\"volume\":0.35}"), CancellationToken.None);
            Assert.Equal("volume_set", (string)r.Link.Last["service"]); Assert.Equal(0.35, (double)r.Link.Last["service_data"]["volume_level"], 3);
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"p\",\"action\":\"bogus\",\"reqId\":\"r1\"}"), CancellationToken.None);
            Assert.Equal("error", (string)r.Msgs.Last()["type"]); Assert.Equal("r1", (string)r.Msgs.Last()["reqId"]);
        }

        [Fact]
        public async Task A_refused_service_call_raises_an_error_message_with_the_reqId_and_no_secrets()
        {
            var r = new Rig(); r.Link.Answer = c => { throw new FloorboardException("Home Assistant: nope token=SECRET123"); };
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"p\",\"action\":\"play\",\"reqId\":\"r9\"}"), CancellationToken.None);
            var m = r.Msgs.Last(); Assert.Equal("error", (string)m["type"]); Assert.Equal("r9", (string)m["reqId"]); Assert.DoesNotContain("SECRET123", m.ToString());
        }

        // ------------------------------------------------------------------ browse
        [Fact]
        public async Task Root_browse_maps_what_HA_offers_and_hides_useless_sources()
        {
            var r = new Rig(); r.Link.Push("media_player.kitchen_sonos", Fx("ha-state-sonos-paused.json"));
            var b = await r.P.BrowseAsync("", 0, 50, CancellationToken.None);
            var browse = r.Link.Cmds.Last(); Assert.Equal("media_player/browse_media", (string)browse["type"]); Assert.Equal("media_player.kitchen_sonos", (string)browse["entity_id"]); Assert.Null(browse["media_content_type"]);
            Assert.Equal(new[] { "Favorites", "Plex", "My media", "Radio Browser" }, b.Items.Select(i => i.Title).ToArray());
            Assert.All(b.Items, i => { Assert.NotNull(i.Path); Assert.Null(i.ItemKey); Assert.Equal("folder", i.Kind); });
            Assert.Equal(4, b.Total);
            Assert.Contains(b.Items, i => i.Title == "Plex" && i.ArtUrl.StartsWith("/api/art/sonos-kitchen/"));
        }

        [Fact]
        public async Task Node_paths_round_trip_to_the_HA_browse_call_and_kinds_map()
        {
            var r = new Rig();
            var root = await r.P.BrowseAsync("", 0, 50, CancellationToken.None);
            var plex = await r.P.BrowseAsync(root.Items.First(i => i.Title == "Plex").Path, 0, 50, CancellationToken.None);
            Assert.Equal("plex", (string)r.Link.Cmds.Last()["media_content_type"]); Assert.Equal(new[] { "Music", "Playlists" }, plex.Items.Select(i => i.Title).ToArray());
            var lib = await r.P.BrowseAsync(plex.Items[0].Path, 0, 50, CancellationToken.None);
            Assert.Equal("library", (string)r.Link.Cmds.Last()["media_content_type"]); Assert.Equal("plex://SERVER0123/5", (string)r.Link.Cmds.Last()["media_content_id"]);
            var artist = lib.Items.First(i => i.Kind == "artist");
            Assert.NotNull(artist.Path); Assert.StartsWith("artist:~", artist.ItemKey);   // artists open and play
            var albums = await r.P.BrowseAsync(artist.Path, 0, 50, CancellationToken.None);
            Assert.All(albums.Items, i => { Assert.Equal("album", i.Kind); Assert.NotNull(i.Path); Assert.StartsWith("album:~", i.ItemKey); });
            var tracks = await r.P.BrowseAsync(albums.Items[0].Path, 0, 50, CancellationToken.None);
            Assert.All(tracks.Items, i => { Assert.Equal("track", i.Kind); Assert.Null(i.Path); Assert.StartsWith("track:~", i.ItemKey); });
            var pls = await r.P.BrowseAsync(plex.Items[1].Path, 0, 50, CancellationToken.None);
            Assert.All(pls.Items, i => Assert.Equal("playlist", i.Kind));
            var favs = await r.P.BrowseAsync(root.Items[0].Path, 0, 50, CancellationToken.None);
            var fav = await r.P.BrowseAsync(favs.Items[0].Path, 0, 50, CancellationToken.None);
            Assert.All(fav.Items, i => { Assert.Equal("playlist", i.Kind); Assert.Null(i.Path); Assert.StartsWith("playlist:~", i.ItemKey); });
        }

        [Fact]
        public async Task Browse_messages_never_carry_HA_urls_or_tokens_and_page_from_one_fetch()
        {
            var r = new Rig();
            var plexPath = (await r.P.BrowseAsync("", 0, 50, CancellationToken.None)).Items.First(i => i.Title == "Plex").Path;
            var lib = (await r.P.BrowseAsync(plexPath, 0, 50, CancellationToken.None)).Items[0].Path;
            int before = r.Link.Cmds.Count;
            var p1 = await r.P.BrowseAsync(lib, 0, 2, CancellationToken.None);
            var p2 = await r.P.BrowseAsync(lib, 2, 2, CancellationToken.None);
            Assert.Equal(before + 1, r.Link.Cmds.Count);   // second page served from the cache
            Assert.Equal(2, p1.Items.Count); Assert.Equal(2, p2.Items.Count); Assert.Equal(4, p1.Total); Assert.Equal(2, p2.Start);
            var txt = p1.ToMessage("sonos-kitchen", "q").ToString() + p2.ToMessage("sonos-kitchen", "q").ToString();
            Assert.DoesNotContain("http", txt); Assert.DoesNotContain("Token", txt); Assert.DoesNotContain("plex.local", txt); Assert.Contains("/api/art/sonos-kitchen/", txt);
        }

        [Fact]
        public async Task A_bad_path_and_a_plex_path_without_a_library_are_errors_with_the_reqId()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.browse\",\"player\":\"p\",\"reqId\":\"b1\",\"path\":\"c:!!!\",\"start\":0,\"count\":10}"), CancellationToken.None);
            Assert.Equal("error", (string)r.Msgs.Last()["type"]);
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.browse\",\"player\":\"p\",\"reqId\":\"b2\",\"path\":\"albums\",\"start\":0,\"count\":10}"), CancellationToken.None);
            Assert.Equal("b2", (string)r.Msgs.Last()["reqId"]); Assert.Equal("error", (string)r.Msgs.Last()["type"]);
        }

        // ------------------------------------------------------------------ play
        [Fact]
        public async Task Play_of_an_HA_item_sends_its_own_type_and_id_with_replace_and_no_shuffle_change()
        {
            var r = new Rig(); r.Link.Push("media_player.kitchen_sonos", Fx("ha-state-sonos-paused.json"));
            var root = await r.P.BrowseAsync("", 0, 50, CancellationToken.None);
            var favs = await r.P.BrowseAsync(root.Items[0].Path, 0, 50, CancellationToken.None);
            var fav = (await r.P.BrowseAsync(favs.Items[0].Path, 0, 50, CancellationToken.None)).Items[0];
            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.play", ["player"] = "p", ["reqId"] = "x", ["itemKey"] = fav.ItemKey }, CancellationToken.None);
            var sv = r.Link.Services; Assert.Single(sv);   // shuffle already off: no shuffle_set
            Assert.Equal("play_media", (string)sv[0]["service"]); Assert.Equal("favorite_item_id", (string)sv[0]["service_data"]["media_content_type"]); Assert.Equal("FV:2/4", (string)sv[0]["service_data"]["media_content_id"]); Assert.Equal("replace", (string)sv[0]["service_data"]["enqueue"]);
        }

        [Fact]
        public async Task Play_with_shuffle_sets_shuffle_first()
        {
            var r = new Rig(); r.Link.Push("media_player.kitchen_sonos", Fx("ha-state-sonos-paused.json"));
            await r.P.PlayAsync("album:~" + HaMediaPlayer.EncodeNode("album", "plex://SERVER0123/110991"), true, CancellationToken.None);
            var sv = r.Link.Services; Assert.Equal("shuffle_set", (string)sv[0]["service"]); Assert.True((bool)sv[0]["service_data"]["shuffle"]);
            Assert.Equal("play_media", (string)sv[1]["service"]); Assert.Equal("plex://SERVER0123/110991", (string)sv[1]["service_data"]["media_content_id"]); Assert.Equal("album", (string)sv[1]["service_data"]["media_content_type"]);
        }

        [Theory]
        [InlineData("album:110991", "plex://SERVER0123/110991"), InlineData("artist:110990", "plex://SERVER0123/110990"), InlineData("playlist:174474", "plex://SERVER0123/174474"),
         InlineData("track:110992", "plex://SERVER0123/110992"), InlineData("track:110992@album:110991", "plex://SERVER0123/110992")]
        public async Task Plex_item_key_plays_on_the_HA_player_as_a_plex_uri(string itemKey, string expectId)
        {
            var r = new Rig(); r.Link.Push("media_player.kitchen_sonos", Fx("ha-state-sonos-paused.json"));
            await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.play", ["player"] = "p", ["itemKey"] = itemKey }, CancellationToken.None);
            var play = r.Link.Services.Last(); Assert.Equal("play_media", (string)play["service"]);
            Assert.Equal("music", (string)play["service_data"]["media_content_type"]); Assert.Equal(expectId, (string)play["service_data"]["media_content_id"]);
            Assert.Equal("media_player.kitchen_sonos", (string)play["target"]["entity_id"]);
            var disc = r.Link.Cmds.First(c => (string)c["type"] == "media_player/browse_media"); Assert.Equal("plex", (string)disc["media_content_type"]);   // the server id comes from HA's own Plex node
        }

        [Fact]
        public async Task Plex_server_id_is_looked_up_once_and_a_configured_one_skips_the_lookup()
        {
            var r = new Rig(); await r.P.PlayAsync("album:1", false, CancellationToken.None); await r.P.PlayAsync("album:2", false, CancellationToken.None);
            Assert.Equal(1, r.Link.Cmds.Count(c => (string)c["type"] == "media_player/browse_media"));
            var l = new FakeLink(); var p = new HaMediaPlayer(new PlayerConfig { Id = "a", Name = "A", Kind = "ha", EntityId = "media_player.a", PlexServerId = "MYID" }, l);
            await p.PlayAsync("album:7", false, CancellationToken.None);
            Assert.DoesNotContain(l.Cmds, c => (string)c["type"] == "media_player/browse_media"); Assert.Equal("plex://MYID/7", (string)l.Last["service_data"]["media_content_id"]);
        }

        [Fact]
        public async Task Bad_item_keys_and_queue_keys_are_errors()
        {
            var r = new Rig();
            foreach (var k in new[] { "queue:5", "album:1/../2", "zzz", "" })
            {
                r.Msgs.Clear();
                await r.P.HandleCommandAsync(new JObject { ["cmd"] = "player.play", ["player"] = "p", ["reqId"] = "z", ["itemKey"] = k }, CancellationToken.None);
                Assert.Equal("error", (string)r.Msgs.Last()["type"]);
            }
            Assert.Empty(r.Link.Services);
        }

        // ------------------------------------------------------------------ search
        [Fact]
        public async Task Search_uses_HA_search_media_when_supported_and_says_so_when_not()
        {
            var r = new Rig(); string e = "media_player.kitchen_sonos";
            r.Link.Push(e, Rig.St("playing", new { supported_features = HaMediaPlayer.FSearch }));
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.search\",\"player\":\"p\",\"reqId\":\"s1\",\"query\":\"  abba \"}"), CancellationToken.None);
            var c = r.Link.Cmds.Last(); Assert.Equal("media_player/search_media", (string)c["type"]); Assert.Equal("abba", (string)c["search_query"]);
            var m = r.Msgs.Last(); Assert.Equal("browse", (string)m["type"]); Assert.Equal("search:abba", (string)m["path"]); Assert.Equal(4, ((JArray)m["items"]).Count);
            r.Link.Push(e, Rig.St("playing", new { supported_features = 0 }));
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.search\",\"player\":\"p\",\"reqId\":\"s2\",\"query\":\"abba\"}"), CancellationToken.None);
            m = r.Msgs.Last(); Assert.Equal("error", (string)m["type"]); Assert.Equal("s2", (string)m["reqId"]); Assert.Contains("not supported", (string)m["message"]);
        }

        sealed class FakeLib : ILibrarySource
        {
            public List<string> Browsed = new List<string>(); public string Searched;
            public Task<BrowseResult> BrowseAsync(string path, int start, int count, CancellationToken ct)
            {
                Browsed.Add(path); var b = new BrowseResult { Path = path, Title = "Home Menu" };
                b.Items.Add(new BrowseItem { Title = "Playlists", Path = "playlists" }); b.Items.Add(new BrowseItem { Title = "Up Next", Path = "queue" }); b.Total = 2; return Task.FromResult(b);
            }
            public Task<BrowseResult> SearchAsync(string q, int n, CancellationToken ct) { Searched = q; return Task.FromResult(new BrowseResult { Path = "search:" + q, Title = "Search: " + q }); }
        }

        [Fact]
        public async Task With_a_Plex_library_the_root_gets_a_Plex_folder_and_plex_paths_and_search_go_to_it()
        {
            var r = new Rig(); var lib = new FakeLib(); r.P.Library = lib;
            var root = await r.P.BrowseAsync("", 0, 50, CancellationToken.None);
            Assert.Equal("Plex library", root.Items[0].Title); Assert.Equal(HaMediaPlayer.PlexPath, root.Items[0].Path); Assert.Equal(5, root.Total);
            var menu = await r.P.BrowseAsync(HaMediaPlayer.PlexPath, 0, 50, CancellationToken.None);
            Assert.Equal(new[] { "Playlists" }, menu.Items.Select(i => i.Title).ToArray()); Assert.Equal("", lib.Browsed.Last());   // Up Next is the Plexamp queue: not offered
            await r.P.BrowseAsync("album/110991", 0, 50, CancellationToken.None); Assert.Equal("album/110991", lib.Browsed.Last());
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.search\",\"player\":\"p\",\"reqId\":\"s\",\"query\":\"abba\"}"), CancellationToken.None);
            Assert.Equal("abba", lib.Searched); Assert.DoesNotContain(r.Link.Cmds, c => (string)c["type"] == "media_player/search_media");
        }

        [Fact]
        public async Task Root_still_offers_the_Plex_library_when_HA_refuses_browse_for_the_entity()
        {
            var r = new Rig(); r.P.Library = new FakeLib(); r.Link.Answer = c => { throw new FloorboardException("Home Assistant: not supported"); };
            var root = await r.P.BrowseAsync("", 0, 50, CancellationToken.None);
            Assert.Single(root.Items); Assert.Equal("Plex library", root.Items[0].Title);
        }

        // ------------------------------------------------------------------ art
        [Fact]
        public async Task Art_is_fetched_through_the_link_by_hash_and_unknown_hashes_are_null()
        {
            var r = new Rig(); r.Link.Push("media_player.kitchen_sonos", Fx("ha-state-sonos-paused.json"));
            string hash = r.P.State.ArtUrl.Substring(r.P.State.ArtUrl.LastIndexOf('/') + 1);
            var a = await r.P.GetArtAsync(hash, CancellationToken.None);
            Assert.NotNull(a); Assert.Equal(new byte[] { 1, 2, 3 }, a.Bytes); Assert.Equal("image/jpeg", a.ContentType);
            Assert.StartsWith("/api/media_player_proxy/media_player.kitchen_sonos?", r.Link.Fetched.Single());
            await r.P.GetArtAsync(hash, CancellationToken.None); Assert.Single(r.Link.Fetched);   // cached
            Assert.Null(await r.P.GetArtAsync("0123456789abcdef0123", CancellationToken.None));
        }

        [Fact]
        public async Task Hub_serves_HA_player_art_by_player_id()
        {
            var link = new FakeLink(); var hub = PlayerHub.FromConfig(new[] { new PlayerConfig { Id = "s1", Name = "S", Kind = "ha", EntityId = "media_player.a" } }, null, null, null, link);
            hub.Start(); link.Push("media_player.a", Rig.St("playing", new { media_title = "T", entity_picture = "/api/media_player_proxy/media_player.a?token=ZZZ&cache=1" }));
            var url = hub.Players[0].ArtUrl; var art = await hub.GetArtAsync("s1", url.Substring(url.LastIndexOf('/') + 1));
            Assert.NotNull(art); Assert.DoesNotContain("ZZZ", url); Assert.Null(await hub.GetArtAsync("nope", "0123456789abcdef0123"));
        }

        sealed class FakeNet2 : IMediaHttp
        {
            public List<string> Urls = new List<string>(), Auth = new List<string>();
            public Task<MediaHttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, int timeoutMs, bool wantBytes, CancellationToken ct)
            { Urls.Add(url); string a = null; if (headers != null) headers.TryGetValue("Authorization", out a); Auth.Add(a); return Task.FromResult(new MediaHttpResult { Status = 200, Bytes = new byte[] { 9 } }); }
        }

        [Fact]
        public async Task Link_adds_the_bearer_token_only_for_HA_itself()
        {
            var http = new FakeNet2();
            var link = new HaLink(new HaOptions { Url = "http://ha.local:8123", Token = "SECRET" }, http);
            await link.FetchAsync("/api/media_player_proxy/x?token=a", 1000, CancellationToken.None);
            Assert.Equal("http://ha.local:8123/api/media_player_proxy/x?token=a", http.Urls.Last()); Assert.Equal("Bearer SECRET", http.Auth.Last());
            await link.FetchAsync("http://plex.local:32400/library/metadata/1/thumb/2?X-Plex-Token=P", 1000, CancellationToken.None);
            Assert.Null(http.Auth.Last());
            await link.FetchAsync("https://i.scdn.co/image/abc", 1000, CancellationToken.None); Assert.Null(http.Auth.Last());
            await link.FetchAsync("http://ha.local:8123/local/x.png", 1000, CancellationToken.None); Assert.Equal("Bearer SECRET", http.Auth.Last());
            var bad = await link.FetchAsync("file:///etc/passwd", 1000, CancellationToken.None); Assert.NotNull(bad.Error);
            var rel = await link.FetchAsync("//evil.example/x", 1000, CancellationToken.None); Assert.NotNull(rel.Error); Assert.Equal(4, http.Urls.Count);
        }

        // ------------------------------------------------------------------ the real link over a scripted socket
        [Fact]
        public async Task HaLink_delivers_current_and_pushed_states_and_sends_service_calls()
        {
            FakeHaSocket sock = null;
            var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok", ReconnectMin = TimeSpan.FromMilliseconds(20), ReconnectMax = TimeSpan.FromMilliseconds(50) };
            o.SocketFactory = () => { sock = new FakeHaSocket { Answer = t => t == "get_states" ? (JToken)new JArray(HaFx.S("media_player.a", "playing", new { friendly_name = "A", media_title = "One" })) : JValue.CreateNull() }; return sock; };
            var link = new HaLink(o); var got = new List<JObject>();
            link.Watch("media_player.a", s => { lock (got) got.Add(s); });
            link.Start();
            try
            {
                Assert.True(await HaTests.Until(() => link.IsUp)); Assert.True(await HaTests.Until(() => { lock (got) return got.Count == 1; }));
                Assert.Equal("playing", (string)got[0]["state"]);
                sock.Push(new JObject { ["type"] = "event", ["id"] = 1, ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "media_player.a", ["new_state"] = HaFx.S("media_player.a", "paused") } } }.ToString());
                Assert.True(await HaTests.Until(() => { lock (got) return got.Count == 2; })); Assert.Equal("paused", (string)got[1]["state"]);
                var late = new List<JObject>(); link.Watch("media_player.a", s => late.Add(s)); Assert.Equal("paused", (string)late.Single()["state"]);   // a late watcher gets the cached state
                await link.CallAsync(new JObject { ["type"] = "call_service", ["domain"] = "media_player", ["service"] = "media_pause" }, CancellationToken.None);
                Assert.Equal("media_pause", (string)sock.Calls.Last()["service"]);
            }
            finally { link.Stop(); }
            Assert.False(link.IsUp);
            await Assert.ThrowsAsync<FloorboardException>(() => link.CallAsync(new JObject { ["type"] = "x" }, CancellationToken.None));
        }

        // ------------------------------------------------------------------ config
        [Fact]
        public void Players_json_accepts_ha_entries_and_the_object_form_with_haAutoPlayers()
        {
            var f = PlayersConfig.LoadFile(@"{""players"":[{""id"":""plexamp-1"",""kind"":""plexamp"",""url"":""http://a:32500""},{""id"":""sonos-living"",""name"":""Living Room"",""kind"":""ha"",""entityId"":""media_player.living_room_sonos"",""libraryPlayer"":"""",""plexServerId"":""S1""}],
              ""haAutoPlayers"":{""platforms"":[""Sonos"",""linkplay""],""exclude"":[""media_player.living_room"",""media_player.x_*""],""includeUnavailable"":true,""libraryPlayer"":""plexamp-1""}}");
            Assert.Equal(2, f.Players.Count); var h = f.Players[1];
            Assert.Equal("ha", h.Kind); Assert.Equal("media_player.living_room_sonos", h.EntityId); Assert.Equal("", h.LibraryPlayer); Assert.Equal("S1", h.PlexServerId); Assert.Equal("Living Room", h.Name);
            Assert.Equal(new[] { "sonos", "linkplay" }, f.Auto.Platforms.ToArray()); Assert.True(f.Auto.IncludeUnavailable); Assert.Equal("plexamp-1", f.Auto.LibraryPlayer);
            Assert.Null(PlayersConfig.LoadFile("[{\"id\":\"ha-1\",\"kind\":\"ha\",\"entityId\":\"media_player.a\"}]").Players[0].LibraryPlayer);
            Assert.Throws<FormatException>(() => PlayersConfig.Load("[{\"id\":\"a\",\"kind\":\"ha\"}]"));
            Assert.Single(PlayersConfig.Load("[{\"id\":\"p\",\"url\":\"http://x\"}]"));   // the array form is unchanged
        }

        [Fact]
        public void Auto_players_filter_by_platform_exclude_availability_and_existing()
        {
            var auto = new HaAutoPlayers(); auto.Platforms.Add("sonos"); auto.Exclude.Add("media_player.skip_*");
            var found = new List<HaMediaPlayerInfo>
            {
                new HaMediaPlayerInfo { EntityId = "media_player.living_room_sonos", Name = "Living Room", Platform = "sonos", State = "playing" },
                new HaMediaPlayerInfo { EntityId = "media_player.living_room", Name = "Living Room", Platform = "sonos", State = "unavailable" },
                new HaMediaPlayerInfo { EntityId = "media_player.kitchen", Name = "Kitchen", Platform = "sonos", State = "paused" },
                new HaMediaPlayerInfo { EntityId = "media_player.skip_me", Name = "Skip", Platform = "sonos", State = "idle" },
                new HaMediaPlayerInfo { EntityId = "media_player.tv", Name = "TV", Platform = "cast", State = "off" },
                new HaMediaPlayerInfo { EntityId = "media_player.hidden", Name = "H", Platform = "sonos", State = "idle", Disabled = true },
                new HaMediaPlayerInfo { EntityId = "media_player.bedroom", Name = "Bedroom", Platform = "sonos", State = "idle" },
            };
            var existing = new List<PlayerConfig> { new PlayerConfig { Id = "mine", Kind = "ha", EntityId = "media_player.bedroom" }, new PlayerConfig { Id = "ha-kitchen", Kind = "plexamp" } };
            var res = PlayersConfig.ExpandAuto(auto, found, existing);
            Assert.Equal(new[] { "media_player.kitchen", "media_player.living_room_sonos" }, res.Select(x => x.EntityId).ToArray());
            Assert.Equal("ha-kitchen-2", res[0].Id);   // id collision with an existing player gets a suffix
            Assert.Equal("ha-living_room_sonos", res[1].Id); Assert.Equal("Living Room", res[1].Name); Assert.All(res, x => Assert.Equal("ha", x.Kind));
            auto.IncludeUnavailable = true; Assert.Contains(PlayersConfig.ExpandAuto(auto, found, existing), x => x.EntityId == "media_player.living_room");
        }

        [Fact]
        public void Hook_builds_ha_players_from_a_link_and_auto_discovery_and_skips_them_without_HA()
        {
            var logs = new List<string>(); var link = new FakeLink();
            var json = @"{""players"":[{""id"":""plexamp-1"",""kind"":""plexamp"",""url"":""http://a:32500"",""plexUrl"":""http://p:32400""}],""haAutoPlayers"":{""platforms"":[""sonos""]}}";
            var hook = PlayerHubHook.Create(json, null, logs.Add, new FakeNet(), null, null, null, link, () => new List<HaMediaPlayerInfo> { new HaMediaPlayerInfo { EntityId = "media_player.living_room_sonos", Name = "Living Room", Platform = "sonos", State = "playing" } });
            var ids = hook.Hub.Players.Select(p => p.Id).ToArray(); Assert.Equal(new[] { "plexamp-1", "ha-living_room_sonos" }, ids);
            Assert.Equal("ha", hook.Hub.Players[1].Kind); Assert.Equal(2, hook.Configs.Count);
            var noHa = PlayerHubHook.Create(json, null, logs.Add, new FakeNet());
            Assert.Equal(new[] { "plexamp-1" }, noHa.Hub.Players.Select(p => p.Id).ToArray()); Assert.Contains(logs, l => l.Contains("no Home Assistant url/token"));
            var down = PlayerHubHook.Create(json, null, logs.Add, new FakeNet(), null, null, null, link, () => { throw new Exception("boom"); });
            Assert.Single(down.Hub.Players); Assert.Contains(logs, l => l.Contains("haAutoPlayers: Home Assistant not reachable"));
        }

        [Fact]
        public void An_HA_player_links_to_the_first_plexamp_library_unless_told_otherwise()
        {
            var cfgs = new[]
            {
                new PlayerConfig { Id = "plexamp-1", Kind = "plexamp", Url = "http://a" },
                new PlayerConfig { Id = "s1", Kind = "ha", EntityId = "media_player.a" },
                new PlayerConfig { Id = "s2", Kind = "ha", EntityId = "media_player.b", LibraryPlayer = "" },
                new PlayerConfig { Id = "s3", Kind = "ha", EntityId = "media_player.c", LibraryPlayer = "plexamp-1" },
            };
            var hub = PlayerHub.FromConfig(cfgs, new FakeNet(), null, null, new FakeLink());
            Assert.NotNull(((HaMediaPlayer)hub.GetPlayer("s1")).Library); Assert.Null(((HaMediaPlayer)hub.GetPlayer("s2")).Library); Assert.Same(hub.GetPlayer("plexamp-1"), ((HaMediaPlayer)hub.GetPlayer("s3")).Library);
            Assert.Null(hub.Get("s1")); Assert.NotNull(hub.Get("plexamp-1"));
        }

        // ------------------------------------------------------------------ HA naming
        [Fact]
        public void Entity_registry_name_wins_over_friendly_name()
        {
            var reg = JObject.Parse("{\"entity_id\":\"switch.x\",\"name\":\"Patio String Lights\"}");
            var st = HaFx.S("switch.x", "on", new { friendly_name = "Smart Plug 1A2B Patio String Lights" });
            Assert.Equal("Patio String Lights", HaNames.Of(reg, st, "switch.x"));
            Assert.Equal("Smart Plug 1A2B Patio String Lights", HaNames.Of(JObject.Parse("{\"name\":null}"), st, "x"));
            Assert.Equal("Smart Plug 1A2B Patio String Lights", HaNames.Of(null, st, "x"));
            Assert.Equal("fallback", HaNames.Of(null, HaFx.S("a.b", "on"), "fallback"));
            // through the source: a light whose registry name is set shows that name alone
            var ha = HaSource.Create(new HaOptions { Url = "http://ha", Token = "t" });
            ha.Apply(new JArray(HaFx.S("light.patio", "on", new { friendly_name = "Smart Plug 1A2B Patio String Lights" }), HaFx.S("light.other", "on", new { friendly_name = "Other Lamp" })), new JArray(), new JArray(),
                JArray.Parse("[{\"entity_id\":\"light.patio\",\"name\":\"Patio String Lights\"},{\"entity_id\":\"light.other\",\"name\":null}]"), null);
            Assert.Contains(ha.Model.Lights, l => l.Name == "Patio String Lights"); Assert.Contains(ha.Model.Lights, l => l.Name == "Other Lamp");
            Assert.DoesNotContain(ha.Model.Lights, l => l.Name.Contains("TP-LINK"));
        }
    }
}
