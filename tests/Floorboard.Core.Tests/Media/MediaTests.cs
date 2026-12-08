using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core.Media;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests.Media
{
    static class MFx
    {
        // fixtures live in the source tree (the test csproj does not copy them), so read them relative to this file
        public static string Read(string name, [CallerFilePath] string here = "") { var d = Path.Combine(Path.GetDirectoryName(here), "fixtures"); if (!Directory.Exists(d)) d = Path.Combine(Path.GetDirectoryName(here), "..", "Media", "fixtures"); return File.ReadAllText(Path.Combine(d, name)); }
    }

    /// <summary>One fake that plays both Plexamp (port 32500, XML) and the Plex server (port 32400, JSON).</summary>
    sealed class FakeNet : IMediaHttp
    {
        public const string Amp = "http://amp:32500", Plex = "http://plex:32400", Token = "SECRETTOKEN123";
        public List<string> Urls = new List<string>();
        public string Timeline = MFx.Read("timeline-stopped.xml");
        public bool AmpDown, PlexDown;
        public bool AcceptShort = true, AcceptFull = true;
        public int ArtCalls;

        public Task<MediaHttpResult> SendAsync(string method, string url, IDictionary<string, string> headers, int timeoutMs, bool wantBytes, CancellationToken ct)
        {
            lock (Urls) Urls.Add(method + " " + url);
            return Task.FromResult(Handle(method, new Uri(url)));
        }

        static MediaHttpResult Json(string s) { return new MediaHttpResult { Status = 200, Body = s, ContentType = "application/json" }; }

        MediaHttpResult Handle(string method, Uri u)
        {
            var p = u.AbsolutePath; var q = u.Query;
            if (u.Port == 32500)
            {
                if (AmpDown) return new MediaHttpResult { Error = "WebException: connect timed out" };
                if (p == "/resources") return new MediaHttpResult { Status = 200, Body = MFx.Read("resources.xml") };
                if (p == "/player/timeline/poll") return new MediaHttpResult { Status = 200, Body = Timeline };
                if (p == "/player/playback/playMedia")
                {
                    bool full = q.Contains("providerIdentifier");
                    if (full ? AcceptFull : AcceptShort) { var id = System.Text.RegularExpressions.Regex.Match(Uri.UnescapeDataString(q), @"key=/library/metadata/(\d+)").Groups[1].Value; Timeline = MFx.Read("timeline-playing.xml").Replace("ratingKey=\"100\"", "ratingKey=\"" + id + "\""); }
                    return new MediaHttpResult { Status = 200, Body = "<Response code=\"200\"/>" };   // Plexamp answers 200 either way
                }
                if (p.StartsWith("/player/")) return new MediaHttpResult { Status = 200, Body = "<Response code=\"200\"/>" };
                return new MediaHttpResult { Status = 404 };
            }
            if (PlexDown) return new MediaHttpResult { Error = "WebException: connect failed" };
            if (!q.Contains("X-Plex-Token=" + Token) && p != "/identity") return new MediaHttpResult { Status = 401 };
            if (p == "/identity") return Json(MFx.Read("plex-identity.json"));
            if (p == "/library/sections") return Json(MFx.Read("plex-sections.json"));
            if (p == "/library/metadata/100") return Json(MFx.Read("plex-metadata-100.json"));
            if (p == "/library/metadata/101") return Json(MFx.Read("plex-metadata-100.json").Replace("Track A", "Track B").Replace("\"100\"", "\"101\""));
            if (p == "/library/sections/7/albums") return Json(MFx.Read("plex-albums.json"));
            if (p == "/library/metadata/10/children") return Json(MFx.Read("plex-album-children.json"));
            if (p == "/hubs/search") return Json(MFx.Read("plex-search.json"));
            if (p == "/playlists") return Json(MFx.Read("plex-playlists.json"));
            if (p == "/playlists/21") return Json(MFx.Read("plex-playlist-21.json"));
            if (p == "/playlists/22") return Json(MFx.Read("plex-playlist-22.json"));
            if (p == "/playQueues" && method == "POST") return Json(MFx.Read("plex-playqueue.json"));
            if (p == "/photo/:/transcode") { ArtCalls++; return new MediaHttpResult { Status = 200, Bytes = new byte[] { 1, 2, 3 }, ContentType = "image/png" }; }
            return new MediaHttpResult { Status = 404 };
        }

        public IEnumerable<string> Calls(string contains) { lock (Urls) return Urls.Where(x => x.Contains(contains)).ToList(); }
    }

    public class MediaTests
    {
        static PlayerConfig Cfg(bool token = true) { return new PlayerConfig { Id = "plexamp-1", Name = "Plexamp", Url = FakeNet.Amp, PlexUrl = FakeNet.Plex, Library = "Music", Token = token ? FakeNet.Token : null }; }

        sealed class Rig
        {
            public FakeNet Net = new FakeNet(); public long Clock = 1000000; public List<string> Log = new List<string>();
            public PlexampPlayer P; public List<PlayerDelta> Deltas = new List<PlayerDelta>(); public List<JObject> Msgs = new List<JObject>();
            public Rig(bool token = true)
            {
                P = new PlexampPlayer(Cfg(token), Net, s => { lock (Log) Log.Add(s); }, () => Clock) { VerifyDelayMs = 1 };
                P.Changed += d => { lock (Deltas) Deltas.AddRange(d); };
                P.Message += m => { lock (Msgs) Msgs.Add(m); };
            }
            public Task Poll() { return P.PollOnceAsync(CancellationToken.None); }
            public List<PlayerDelta> Take() { Thread.Sleep(60); lock (Deltas) { var l = Deltas.ToList(); Deltas.Clear(); return l; } }
            /// <summary>Waits (up to 5 s) until a delta matching <paramref name="p"/> has arrived: Changed is raised on the thread pool, so a slow machine can deliver late.</summary>
            public void WaitFor(Func<PlayerDelta, bool> p) { var end = DateTime.UtcNow.AddSeconds(5); while (DateTime.UtcNow < end) { lock (Deltas) if (Deltas.Any(p)) return; Thread.Sleep(10); } }
        }

        // ---------------------------------------------------------------- timeline
        [Fact]
        public void Timeline_parses_state_modes_and_volume()
        {
            var t = TimelineInfo.Parse(MFx.Read("timeline-paused-shuffle-all.xml"));
            Assert.Equal("paused", t.State); Assert.True(t.Shuffle); Assert.Equal(2, t.Repeat); Assert.Equal(60000, t.TimeMs); Assert.Equal(0.35, t.Volume.Value, 3);
            Assert.Equal("stopped", TimelineInfo.Parse(MFx.Read("timeline-stopped.xml")).State);
            Assert.Null(TimelineInfo.Parse("not xml"));
        }

        [Fact]
        public async Task Playing_state_maps_with_metadata_and_art_url_without_secrets()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-playing.xml");
            await r.Poll();
            var s = r.P.State;
            Assert.True(s.Online); Assert.Equal("playing", s.State); Assert.Equal("Track A", s.Title); Assert.Equal("Artist One", s.Artist); Assert.Equal("First Album", s.Album);
            Assert.Equal(215000, s.DurationMs); Assert.Equal(42000, s.PositionMs); Assert.Equal(r.Clock, s.PositionAt); Assert.Equal(0.35, s.Volume.Value, 3);
            Assert.True(s.CanNext && s.CanPrev); Assert.False(s.Shuffle); Assert.Equal("off", s.Repeat);
            Assert.Matches(@"^/api/art/plexamp-1/[0-9a-f]{20}$", s.ArtUrl);
            Assert.DoesNotContain(FakeNet.Token, s.ArtUrl); Assert.DoesNotContain("library", s.ArtUrl); Assert.DoesNotContain("thumb", s.ArtUrl);
        }

        [Fact]
        public async Task Only_real_changes_are_emitted_and_position_only_on_seek_track_change_or_10s()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-playing.xml");
            await r.Poll(); var first = r.Take();
            Assert.Contains(first, d => d.Prop == "title"); Assert.Contains(first, d => d.Prop == "positionMs");

            // 1.5 s later playing normally: nothing at all
            r.Clock += 1500; r.Net.Timeline = r.Net.Timeline.Replace("time=\"42000\"", "time=\"43500\"");
            await r.Poll(); Assert.Empty(r.Take());
            // 5 more polls, still normal progress, still nothing (7.5 s since anchor)
            for (int i = 0; i < 4; i++) { r.Clock += 1500; r.Net.Timeline = r.Net.Timeline.Replace("time=\"" + (43500 + i * 1500) + "\"", "time=\"" + (45000 + i * 1500) + "\""); await r.Poll(); Assert.Empty(r.Take()); }
            // 10 s since the anchor: a position delta (and only position)
            r.Clock += 3000; r.Net.Timeline = r.Net.Timeline.Replace("time=\"49500\"", "time=\"52500\"");
            await r.Poll(); var per = r.Take();
            Assert.Equal(new[] { "positionAt", "positionMs" }, per.Select(d => d.Prop).OrderBy(x => x).ToArray());
            // seek: position jumps
            r.Clock += 1500; r.Net.Timeline = r.Net.Timeline.Replace("time=\"52500\"", "time=\"120000\"");
            await r.Poll(); var seek = r.Take();
            Assert.Contains(seek, d => d.Prop == "positionMs" && (long)d.Value == 120000);
            // track change
            r.Clock += 1500; r.Net.Timeline = r.Net.Timeline.Replace("ratingKey=\"100\"", "ratingKey=\"101\"").Replace("time=\"120000\"", "time=\"0\"");
            await r.Poll(); var tc = r.Take();
            Assert.Contains(tc, d => d.Prop == "title" && (string)d.Value == "Track B"); Assert.Contains(tc, d => d.Prop == "positionMs");
        }

        [Fact]
        public async Task Pause_shuffle_repeat_and_stop_map()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-paused-shuffle-all.xml");
            await r.Poll();
            var s = r.P.State; Assert.Equal("paused", s.State); Assert.True(s.Shuffle); Assert.Equal("all", s.Repeat);
            r.Net.Timeline = MFx.Read("timeline-stopped.xml"); r.Clock += 1500; await r.Poll();
            s = r.P.State; Assert.Equal("stopped", s.State); Assert.Equal("", s.Title); Assert.False(s.CanNext); Assert.Equal(0, s.PositionMs);
        }

        // ---------------------------------------------------------------- offline
        [Fact]
        public void Backoff_is_5_10_20_40_60_and_stays()
        {
            Assert.Equal(new[] { 5000, 10000, 20000, 40000, 60000, 60000, 60000 }, Enumerable.Range(1, 7).Select(Backoff.DelayMs).ToArray());
        }

        [Fact]
        public async Task Unreachable_plexamp_is_offline_once_without_log_spam_then_recovers()
        {
            var r = new Rig(); r.Net.AmpDown = true;
            for (int i = 0; i < 3; i++) await Assert.ThrowsAsync<MediaException>(() => r.Poll());
            Assert.False(r.P.State.Online);
            // the loop is what logs and counts failures: run it for real with a tiny clock-free check
            r.P.Start(); await Task.Delay(300);
            Assert.False(r.P.State.Online);
            Assert.True(r.Log.Count(l => l.Contains("unreachable")) <= 1, "offline must be logged once, not per attempt");
            int attempts = r.Net.Calls("timeline/poll").Count();
            await Task.Delay(300);
            Assert.Equal(attempts, r.Net.Calls("timeline/poll").Count());   // backing off 5 s: no hammering
            r.P.Stop();
            r.Net.AmpDown = false; r.Net.Timeline = MFx.Read("timeline-playing.xml");
            await r.Poll(); Assert.True(r.P.State.Online); Assert.Equal("playing", r.P.State.State);
            Assert.Contains(r.Log, l => l.Contains("online"));
        }

        [Fact]
        public async Task Going_offline_publishes_online_false_once()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-playing.xml"); await r.Poll(); r.WaitFor(x => x.Prop == "online"); r.Take();
            r.Net.AmpDown = true; r.P.Start(); await Task.Delay(300); r.P.Stop();
            var d = r.Take();
            Assert.Single(d, x => x.Prop == "online"); Assert.Equal(false, d.First(x => x.Prop == "online").Value);
            Assert.False(r.P.State.Online); Assert.Equal("stopped", r.P.State.State);
        }

        [Fact]
        public async Task Plex_down_does_not_take_the_player_offline()
        {
            var r = new Rig(); r.Net.PlexDown = true; r.Net.Timeline = MFx.Read("timeline-playing.xml");
            await r.Poll();
            Assert.True(r.P.State.Online); Assert.Equal("playing", r.P.State.State); Assert.Equal("", r.P.State.Title);
        }

        // ---------------------------------------------------------------- transport
        [Theory]
        [InlineData("play", "/player/playback/play")] [InlineData("pause", "/player/playback/pause")] [InlineData("stop", "/player/playback/stop")]
        [InlineData("next", "/player/playback/skipNext")] [InlineData("prev", "/player/playback/skipPrevious")]
        public async Task Transport_maps_to_plexamp_player_api(string action, string path)
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"plexamp-1\",\"action\":\"" + action + "\"}"), CancellationToken.None);
            var c = r.Net.Calls(path).Single(); Assert.Contains("type=music", c); Assert.Contains("commandID=", c);
        }

        [Fact]
        public async Task PlayPause_follows_state_and_seek_sends_offset()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-playing.xml"); await r.Poll();
            await r.P.TransportAsync("playPause", 0, CancellationToken.None);
            Assert.Single(r.Net.Calls("/player/playback/pause"));
            Assert.Equal("paused", r.P.State.State);   // optimistic
            await r.P.TransportAsync("seek", 90000, CancellationToken.None);
            Assert.Contains("offset=90000", r.Net.Calls("seekTo").Single());
            Assert.Equal(90000, r.P.State.PositionMs);
        }

        [Fact]
        public async Task Mode_sends_setParameters()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.mode\",\"player\":\"plexamp-1\",\"shuffle\":true,\"repeat\":\"all\"}"), CancellationToken.None);
            var c = r.Net.Calls("setParameters").Single(); Assert.Contains("shuffle=1", c); Assert.Contains("repeat=2", c);
            Assert.True(r.P.State.Shuffle); Assert.Equal("all", r.P.State.Repeat);
        }

        [Fact]
        public async Task Volume_command_sets_plexamp_volume()
        {
            var r = new Rig(); await r.P.SetVolumeAsync(0, CancellationToken.None);
            Assert.Contains("volume=0", r.Net.Calls("setParameters").Single());
        }

        [Fact]
        public async Task Failure_raises_an_error_message_with_reqId_and_never_throws()
        {
            var r = new Rig(); r.Net.AmpDown = true;
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"plexamp-1\",\"action\":\"play\",\"reqId\":\"r9\"}"), CancellationToken.None);
            var m = r.Msgs.Single(); Assert.Equal("error", (string)m["type"]); Assert.Equal("r9", (string)m["reqId"]);
        }

        // ---------------------------------------------------------------- play
        [Fact]
        public void ItemKeys_resolve()
        {
            string c, s;
            Assert.True(PlexampPlayer.TryResolve("album:10", out c, out s)); Assert.Equal("/library/metadata/10", c); Assert.Null(s);
            Assert.True(PlexampPlayer.TryResolve("track:101@album:10", out c, out s)); Assert.Equal("/library/metadata/10", c); Assert.Equal("/library/metadata/101", s);
            Assert.True(PlexampPlayer.TryResolve("track:5@playlist:20", out c, out s)); Assert.Equal("/playlists/20", c);
            Assert.True(PlexampPlayer.TryResolve("playlist:20", out c, out s)); Assert.Equal("/playlists/20", c);
            Assert.False(PlexampPlayer.TryResolve("album:1/../../x", out c, out s)); Assert.False(PlexampPlayer.TryResolve("album:1@track:2", out c, out s));
        }

        [Fact]
        public async Task Dry_run_resolves_without_touching_plex_queues_or_plexamp()
        {
            var r = new Rig();
            var d = await r.P.PlayAsync("track:101@album:10", false, true, CancellationToken.None);
            Assert.Contains("POST /playQueues?", d);
            Assert.Empty(r.Net.Calls("POST http://plex:32400/playQueues")); Assert.Empty(r.Net.Calls("playMedia"));
        }

        [Fact]
        public async Task Play_builds_queue_and_uses_short_form_first()
        {
            var r = new Rig();
            var how = await r.P.PlayAsync("track:101@album:10", false, false, CancellationToken.None);
            Assert.Equal("short", how);
            var q = r.Net.Calls("POST http://plex:32400/playQueues").Single(); Assert.Contains("uri=server%3A%2F%2FSERVER1%2Fcom.plexapp.plugins.library%2Flibrary%2Fmetadata%2F10", q); Assert.Contains("key=%2Flibrary%2Fmetadata%2F101", q);
            var pm = r.Net.Calls("playMedia").Single(); Assert.DoesNotContain("providerIdentifier", pm); Assert.Contains("containerKey=", pm); Assert.Contains("machineIdentifier=SERVER1", pm);
            Assert.Equal("Track B", r.P.State.Title);
        }

        [Fact]
        public async Task Player_play_command_passes_shuffle_to_the_play_queue()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.play\",\"player\":\"plexamp-1\",\"itemKey\":\"album:10\",\"shuffle\":true}"), CancellationToken.None);
            Assert.Contains("shuffle=1", r.Net.Calls("POST http://plex:32400/playQueues").Single());
            var r2 = new Rig();
            await r2.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.play\",\"player\":\"plexamp-1\",\"itemKey\":\"album:10\"}"), CancellationToken.None);
            Assert.Contains("shuffle=0", r2.Net.Calls("POST http://plex:32400/playQueues").Single());
        }

        [Fact]
        public async Task Play_falls_back_to_full_form_when_short_is_ignored_and_remembers_it()
        {
            var r = new Rig(); r.Net.AcceptShort = false;
            Assert.Equal("full", await r.P.PlayAsync("album:10", false, false, CancellationToken.None));
            Assert.Equal(2, r.Net.Calls("playMedia").Count());
            var full = r.Net.Calls("playMedia").Last(); Assert.Contains("providerIdentifier=com.plexapp.plugins.library", full); Assert.Contains("address=plex", full); Assert.Contains("port=32400", full);
            // next play goes straight to the full form
            r.Net.Timeline = MFx.Read("timeline-stopped.xml"); r.Net.Urls.Clear();
            await r.P.PlayAsync("track:101@album:10", false, false, CancellationToken.None);
            Assert.Single(r.Net.Calls("playMedia")); Assert.Contains("providerIdentifier", r.Net.Calls("playMedia").Single());
        }

        [Fact]
        public async Task Play_reports_unconfirmed_when_neither_form_works()
        {
            var r = new Rig(); r.Net.AcceptShort = r.Net.AcceptFull = false;
            Assert.Equal("unconfirmed", await r.P.PlayAsync("track:101@album:10", false, false, CancellationToken.None));
            Assert.Equal(2, r.Net.Calls("playMedia").Count());
        }

        [Fact]
        public async Task Play_without_token_gives_a_clear_error_and_no_playmedia()
        {
            var r = new Rig(false);
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.play\",\"player\":\"plexamp-1\",\"itemKey\":\"album:10\",\"reqId\":\"r1\"}"), CancellationToken.None);
            Assert.Contains("token", (string)r.Msgs.Single()["message"]); Assert.Empty(r.Net.Calls("playMedia"));
        }

        // ---------------------------------------------------------------- browse + art
        [Fact]
        public async Task Browse_root_and_albums_paged()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.browse\",\"player\":\"plexamp-1\",\"reqId\":\"b1\",\"path\":\"\",\"start\":0,\"count\":50}"), CancellationToken.None);
            var root = r.Msgs.Last(); Assert.Equal("browse", (string)root["type"]); Assert.Equal("b1", (string)root["reqId"]); Assert.Equal("Home Menu", (string)root["title"]);
            Assert.Equal("Playlists", (string)root["items"][0]["title"]); Assert.Equal("playlists", (string)root["items"][0]["path"]);

            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.browse\",\"player\":\"plexamp-1\",\"reqId\":\"b2\",\"path\":\"albums\",\"start\":0,\"count\":2}"), CancellationToken.None);
            var m = r.Msgs.Last(); Assert.Equal(57, (int)m["total"]); Assert.Equal("First Album", (string)m["items"][0]["title"]); Assert.Equal("Artist One", (string)m["items"][0]["subtitle"]);
            Assert.Equal("album:10", (string)m["items"][0]["itemKey"]); Assert.Equal("album/10", (string)m["items"][0]["path"]);
            Assert.Contains("X-Plex-Container-Start=0", r.Net.Calls("sections/7/albums").Single()); Assert.Contains("X-Plex-Container-Size=2", r.Net.Calls("sections/7/albums").Single());
            Assert.DoesNotContain(FakeNet.Token, m.ToString()); Assert.DoesNotContain("/library/metadata", (string)m["items"][0]["artUrl"]);
        }

        [Fact]
        public async Task Search_groups_hubs_and_never_leaks_the_token()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.search\",\"player\":\"plexamp-1\",\"reqId\":\"s1\",\"query\":\" dead mau5 \",\"count\":5}"), CancellationToken.None);
            var m = r.Msgs.Last(); Assert.Equal("browse", (string)m["type"]); Assert.Equal("s1", (string)m["reqId"]); Assert.Equal("search:dead mau5", (string)m["path"]);
            Assert.Equal(new[] { "artist", "album", "track", "playlist" }, m["items"].Select(i => (string)i["kind"]).ToArray());
            Assert.Equal("artist:1", (string)m["items"][0]["itemKey"]); Assert.Equal("artist/1", (string)m["items"][0]["path"]);
            Assert.Equal("track:3", (string)m["items"][2]["itemKey"]); Assert.Null(m["items"][2]["path"]);
            Assert.Equal("playlist:20", (string)m["items"][3]["itemKey"]);
            var call = r.Net.Calls("/hubs/search").Single(); Assert.Contains("query=dead%20mau5", call); Assert.Contains("sectionId=7", call); Assert.Contains("limit=5", call);
            Assert.DoesNotContain(FakeNet.Token, m.ToString());
        }

        [Fact]
        public async Task Search_rejects_empty_queries_and_needs_the_token()
        {
            var r = new Rig();
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.search\",\"player\":\"plexamp-1\",\"reqId\":\"s2\",\"query\":\"   \"}"), CancellationToken.None);
            Assert.Equal("error", (string)r.Msgs.Last()["type"]); Assert.Equal("s2", (string)r.Msgs.Last()["reqId"]); Assert.Empty(r.Net.Calls("/hubs/search"));
            var r2 = new Rig(false);
            await r2.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.search\",\"player\":\"plexamp-1\",\"query\":\"x\"}"), CancellationToken.None);
            Assert.Contains("token", (string)r2.Msgs.Last()["message"]);
        }

        [Fact]
        public async Task Browse_album_tracks_carry_container_in_itemKey()
        {
            var r = new Rig();
            var res = await r.P.BrowseAsync("album/10", 0, 50, CancellationToken.None);
            Assert.Equal(new[] { "track:100@album:10", "track:101@album:10" }, res.Items.Select(i => i.ItemKey).ToArray());
            Assert.All(res.Items, i => Assert.Null(i.Path));
        }

        [Fact]
        public async Task Playlists_hide_smart_playlists_of_other_libraries()
        {
            var r = new Rig();
            var res = await r.P.BrowseAsync("playlists", 0, 50, CancellationToken.None);
            Assert.Equal(new[] { "playlist:20", "playlist:22" }, res.Items.Select(i => i.ItemKey).ToArray());
        }

        [Fact]
        public async Task Browse_without_token_says_so_and_bad_path_is_an_error()
        {
            var r = new Rig(false);
            await r.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.browse\",\"player\":\"plexamp-1\",\"reqId\":\"b3\",\"path\":\"albums\"}"), CancellationToken.None);
            Assert.Contains("token", (string)r.Msgs.Last()["message"]);
            var r2 = new Rig();
            await r2.P.HandleCommandAsync(JObject.Parse("{\"cmd\":\"player.browse\",\"player\":\"plexamp-1\",\"path\":\"../etc\"}"), CancellationToken.None);
            Assert.Equal("error", (string)r2.Msgs.Last()["type"]);
        }

        [Fact]
        public async Task Art_is_fetched_server_side_from_the_hash_and_cached()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-playing.xml"); await r.Poll();
            var hash = r.P.State.ArtUrl.Split('/').Last();
            var a = await r.P.GetArtAsync(hash, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3 }, a.Bytes); Assert.Equal("image/png", a.ContentType);
            var url = r.Net.Calls("photo/:/transcode").Single(); Assert.Contains("width=300", url); Assert.Contains("url=%2Flibrary%2Fmetadata%2F10%2Fthumb%2F111", url);
            await r.P.GetArtAsync(hash, CancellationToken.None); Assert.Equal(1, r.Net.ArtCalls);
            Assert.Null(await r.P.GetArtAsync("ffffffffffffffffffff", CancellationToken.None));   // unknown hash is never turned into a Plex path
        }

        [Fact]
        public async Task The_token_never_appears_in_logs_or_panel_data()
        {
            var r = new Rig(); r.Net.Timeline = MFx.Read("timeline-playing.xml"); r.Net.PlexDown = true;
            await r.Poll(); r.Net.PlexDown = false;
            await r.P.PlayAsync("album:10", false, false, CancellationToken.None);
            await r.P.BrowseAsync("albums", 0, 5, CancellationToken.None);
            lock (r.Log) Assert.DoesNotContain(r.Log, l => l.Contains(FakeNet.Token));
            Assert.DoesNotContain(FakeNet.Token, r.P.State.ToJson().ToString());
            lock (r.Deltas) Assert.DoesNotContain(r.Deltas, d => (d.Value ?? "").ToString().Contains(FakeNet.Token));
        }

        // ---------------------------------------------------------------- config + hub
        [Fact]
        public void Config_resolves_tokens_from_env_and_ref_never_from_the_file()
        {
            var json = "[{\"id\":\"plexamp-1\",\"name\":\"Den\",\"kind\":\"plexamp\",\"url\":\"http://1.2.3.4:32500/\",\"plexUrl\":\"http://5.6.7.8:32400\",\"library\":\"Music\",\"tokenRef\":\"plex\"}," +
                       "{\"id\":\"plexamp-2\",\"url\":\"http://1.2.3.5:32500\",\"tokenEnv\":\"MY_TOK\"},{\"id\":\"plexamp-3\",\"url\":\"http://1.2.3.6:32500\"}]";
            var l = PlayersConfig.Load(json, k => k == "plex" ? "FROMREF" : null, k => k == "MY_TOK" ? "FROMENV" : k == "PLEX_TOKEN" ? "DEFAULT" : null, "PLEX_TOKEN");
            Assert.Equal("http://1.2.3.4:32500", l[0].Url); Assert.Equal("FROMREF", l[0].Token);
            Assert.Equal("FROMENV", l[1].Token); Assert.Equal("plexamp-2", l[1].Name); Assert.Equal("DEFAULT", l[2].Token);
            Assert.Null(PlayersConfig.Load("[{\"id\":\"a\",\"url\":\"http://x\"}]", null, k => null)[0].Token);
            Assert.Throws<FormatException>(() => PlayersConfig.Load("[{\"id\":\"a\"}]"));
        }

        [Fact]
        public async Task Hub_routes_commands_snapshots_and_art()
        {
            var net = new FakeNet(); net.Timeline = MFx.Read("timeline-playing.xml");
            var hub = PlayerHub.FromConfig(new[] { Cfg() }, net);
            var msgs = new List<JObject>(); hub.Message += m => msgs.Add(m);
            Assert.Single(hub.Players); Assert.False(hub.Players[0].Online);
            await hub.Get("plexamp-1").PollOnceAsync(CancellationToken.None);
            Assert.True(hub.Players[0].Online);
            await hub.HandleAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"plexamp-1\",\"action\":\"next\"}"));
            Assert.Single(net.Calls("skipNext"));
            await hub.HandleAsync(JObject.Parse("{\"cmd\":\"player.transport\",\"player\":\"nope\",\"action\":\"next\",\"reqId\":\"q\"}"));
            Assert.Equal("unknown player", (string)msgs.Single()["message"]);
            Assert.NotNull(await hub.GetArtAsync("plexamp-1", hub.Players[0].ArtUrl.Split('/').Last()));
            Assert.Null(await hub.GetArtAsync("nope", "x"));
            hub.Dispose();
        }
    }
}
