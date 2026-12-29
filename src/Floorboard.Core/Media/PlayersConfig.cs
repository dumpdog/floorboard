using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>One entry of players.json. The Plex token is NEVER stored here: tokenEnv names an environment variable, tokenRef a name the host resolves to a secret (the Docker host resolves every tokenRef to the Plex token file).</summary>
    public sealed class PlayerConfig
    {
        public string Id = "", Name = "", Kind = "plexamp", Url = "", PlexUrl = "", Library = "", TokenEnv = "", TokenRef = "";
        /// <summary>The raw JSON entry, so a home source can read its own extra keys (for example a source id) without Core knowing them.</summary>
        public JObject Raw;
        /// <summary>kind "ha": the Home Assistant media_player entity id, e.g. media_player.living_room_sonos.</summary>
        public string EntityId = "";
        /// <summary>kind "ha": the plexamp player whose Plex library this player shows and searches. null (key absent) = the first plexamp player, "" = none.</summary>
        public string LibraryPlayer;
        /// <summary>kind "ha": machine identifier of the Plex server as Home Assistant knows it; empty = found by browsing HA's Plex node.</summary>
        public string PlexServerId = "";
        /// <summary>kind "ha": optional TV companion config (Android TV / Shield app detection and Plex/Plezy/Jellyfin rich media overlay).</summary>
        public TvCompanionConfig Tv;
        /// <summary>kind "sonosLineIn": icon name shown for the source ("turntable" by default).</summary>
        public string Icon = "";
        /// <summary>Resolved at load time, in memory only.</summary>
        public string Token;
    }

    /// <summary>Optional "tv" block on a kind "ha" player: companion entities for active TV app and rich video/media metadata overlay.</summary>
    public sealed class TvCompanionConfig
    {
        /// <summary>Entity IDs or * glob patterns on media_player.* or remote.* (e.g. Android TV Remote, Cast, remote).</summary>
        public List<string> AppEntities = new List<string>();
        /// <summary>Entity IDs or * glob patterns on media_player.* (e.g. Plex, Plezy, Jellyfin, Emby).</summary>
        public List<string> MediaEntities = new List<string>();
        /// <summary>Primary speaker source names (case-insensitive) that indicate TV mode; defaults to ["TV"].</summary>
        public List<string> Sources = new List<string>();
        /// <summary>"tv" (default: activate when primary speaker is in TV mode) or "always" (activate whenever primary speaker is online and not off/standby).</summary>
        public string When = "tv";
        /// <summary>App shortcuts of the panel's TV remote. null (key absent) = the panel's own list, empty = none.</summary>
        public List<TvAppConfig> Apps;
    }

    /// <summary>One app shortcut: what the button says, and the package id or link <see cref="HaMediaPlayer.TvActivityFor"/> accepts.</summary>
    public sealed class TvAppConfig { public string Name = "", App = ""; }

    public static class PlayersConfig
    {
        /// <param name="resolveRef">tokenRef -> token (the host passes its secret lookup); may be null.</param>
        /// <param name="getEnv">environment lookup; defaults to Environment.GetEnvironmentVariable.</param>
        /// <param name="defaultTokenEnv">variable used when an entry names neither tokenEnv nor tokenRef (for hosts that read the token from one environment variable).</param>
        public static List<PlayerConfig> Load(string json, Func<string, string> resolveRef = null, Func<string, string> getEnv = null, string defaultTokenEnv = null)
        {
            return LoadFile(json, resolveRef, getEnv, defaultTokenEnv).Players;
        }

        /// <summary>
        /// players.json is either a JSON array of players (the original shape) or an object {"players":[...], "haAutoPlayers":{...}}.
        /// haAutoPlayers: {"platforms":["sonos","linkplay"], "exclude":["media_player.living_room_tv","media_player.garage_speaker"], "includeUnavailable":false, "libraryPlayer":null}
        /// adds every Home Assistant media_player of those registry platforms (see <see cref="ExpandAuto"/>).
        /// </summary>
        public static PlayersFile LoadFile(string json, Func<string, string> resolveRef = null, Func<string, string> getEnv = null, string defaultTokenEnv = null)
        {
            getEnv = getEnv ?? Environment.GetEnvironmentVariable;
            var list = new List<PlayerConfig>();
            var root = JToken.Parse(json);
            var file = new PlayersFile { Players = list };
            JArray arr = root as JArray;
            if (arr == null)
            {
                var ro = root as JObject;
                if (ro == null) throw new FormatException("players.json must be a JSON array or an object with \"players\"");
                arr = ro["players"] as JArray ?? new JArray();
                var au = ro["haAutoPlayers"] as JObject;
                if (au != null)
                {
                    file.Auto = new HaAutoPlayers();
                    foreach (var p in au["platforms"] as JArray ?? new JArray()) file.Auto.Platforms.Add(((string)p ?? "").Trim().ToLowerInvariant());
                    foreach (var p in au["exclude"] as JArray ?? new JArray()) file.Auto.Exclude.Add(((string)p ?? "").Trim());
                    file.Auto.IncludeUnavailable = au["includeUnavailable"] != null && au["includeUnavailable"].Type == JTokenType.Boolean && (bool)au["includeUnavailable"];
                    if (au["libraryPlayer"] != null && au["libraryPlayer"].Type == JTokenType.String) file.Auto.LibraryPlayer = (string)au["libraryPlayer"];
                }
            }
            foreach (var t in arr)
            {
                var o = t as JObject; if (o == null) continue;
                var c = new PlayerConfig
                {
                    Id = S(o, "id"), Name = S(o, "name"), Kind = S(o, "kind"), Url = S(o, "url").TrimEnd('/'), PlexUrl = S(o, "plexUrl").TrimEnd('/'),
                    Library = S(o, "library"), TokenEnv = S(o, "tokenEnv"), TokenRef = S(o, "tokenRef")
                };
                c.Raw = o;
                if (c.Kind == "") c.Kind = "plexamp";
                if (c.Name == "") c.Name = c.Id;
                if (c.Kind == LineInSource.Kind)
                {
                    // a line-in source (a Sonos Port/Connect with a turntable on its line-in): a choosable source on the speakers, never a player
                    c.EntityId = S(o, "entityId");
                    if (c.Id == "" || !c.EntityId.StartsWith("media_player.")) throw new FormatException("each sonosLineIn source needs id and entityId (media_player.xxx)");
                    file.Sources.Add(new LineInSource { Id = c.Id, Name = TextClean.Name(c.Name), EntityId = c.EntityId, Icon = S(o, "icon") == "" ? "turntable" : S(o, "icon") });
                    continue;
                }
                if (c.Kind == "ha")
                {
                    c.EntityId = S(o, "entityId"); c.PlexServerId = S(o, "plexServerId");
                    var lp = o["libraryPlayer"]; if (lp != null && lp.Type == JTokenType.String) c.LibraryPlayer = (string)lp;
                    if (c.Id == "" || !c.EntityId.StartsWith("media_player.")) throw new FormatException("each ha player needs id and entityId (media_player.xxx)");
                    c.Tv = ParseTv(o["tv"], c.Id);
                    list.Add(c); continue;
                }
                if (c.Id == "" || c.Url == "") throw new FormatException("each player needs id and url");
                string tok = null;
                if (c.TokenEnv != "") tok = getEnv(c.TokenEnv);
                if (string.IsNullOrEmpty(tok) && c.TokenRef != "" && resolveRef != null) tok = resolveRef(c.TokenRef);
                if (string.IsNullOrEmpty(tok) && c.TokenEnv == "" && c.TokenRef == "" && !string.IsNullOrEmpty(defaultTokenEnv)) tok = getEnv(defaultTokenEnv);
                c.Token = string.IsNullOrEmpty(tok) ? null : tok;
                list.Add(c);
            }
            return file;
        }

        /// <summary>Home Assistant media_players for haAutoPlayers: registry platform in the list, not excluded (glob patterns on the entity id, * allowed), not unavailable at start, not already configured. Ids are "ha-" + object id.</summary>
        public static List<PlayerConfig> ExpandAuto(HaAutoPlayers auto, IEnumerable<HaMediaPlayerInfo> found, IEnumerable<PlayerConfig> existing)
        {
            var res = new List<PlayerConfig>(); if (auto == null) return res;
            var used = new HashSet<string>((existing ?? new List<PlayerConfig>()).Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            var taken = new HashSet<string>((existing ?? new List<PlayerConfig>()).Where(x => x.EntityId != "").Select(x => x.EntityId), StringComparer.OrdinalIgnoreCase);
            var ex = auto.Exclude.Where(x => x != "").Select(p => new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(p).Replace("\\*", ".*") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
            foreach (var f in found.OrderBy(x => x.EntityId, StringComparer.Ordinal))
            {
                if (!auto.Platforms.Contains((f.Platform ?? "").ToLowerInvariant())) continue;
                if (taken.Contains(f.EntityId) || ex.Any(r => r.IsMatch(f.EntityId))) continue;
                if (f.Disabled || (f.State == "unavailable" && !auto.IncludeUnavailable)) continue;
                string id = "ha-" + System.Text.RegularExpressions.Regex.Replace(f.EntityId.Substring(f.EntityId.IndexOf('.') + 1), "[^A-Za-z0-9_-]", "-");
                if (id.Length > 40) id = id.Substring(0, 40);
                string baseId = id; for (int n = 2; used.Contains(id); n++) id = baseId + "-" + n;
                used.Add(id);
                res.Add(new PlayerConfig { Id = id, Name = string.IsNullOrWhiteSpace(f.Name) ? f.EntityId : f.Name, Kind = "ha", EntityId = f.EntityId, LibraryPlayer = auto.LibraryPlayer });
            }
            return res;
        }

        private static TvCompanionConfig ParseTv(JToken tok, string playerId)
        {
            if (tok == null || tok.Type == JTokenType.Null) return null;
            var o = tok as JObject;
            if (o == null) throw new FormatException("player " + playerId + ": tv must be an object");
            var tv = new TvCompanionConfig();
            ReadStringList(o["appEntities"], tv.AppEntities, "player " + playerId + ": tv.appEntities");
            ReadStringList(o["mediaEntities"], tv.MediaEntities, "player " + playerId + ": tv.mediaEntities");
            ReadStringList(o["sources"], tv.Sources, "player " + playerId + ": tv.sources");
            if (tv.Sources.Count == 0) tv.Sources.Add("TV");
            var wt = o["when"];
            if (wt != null && wt.Type != JTokenType.Null)
            {
                if (wt.Type != JTokenType.String) throw new FormatException("player " + playerId + ": tv.when must be \"tv\" or \"always\"");
                string w = ((string)wt).Trim().ToLowerInvariant();
                if (w != "" && w != "tv" && w != "always") throw new FormatException("player " + playerId + ": tv.when must be \"tv\" or \"always\"");
                tv.When = w == "" ? "tv" : w;
            }
            tv.Apps = ParseTvApps(o["apps"], "player " + playerId + ": tv.apps");
            return tv;
        }

        private static List<TvAppConfig> ParseTvApps(JToken tok, string label)
        {
            if (tok == null || tok.Type == JTokenType.Null) return null;
            var arr = tok as JArray;
            if (arr == null) throw new FormatException(label + " must be an array of {name, app}");
            var res = new List<TvAppConfig>();
            for (int i = 0; i < arr.Count; i++)
            {
                var o = arr[i] as JObject; string at = label + "[" + i + "]";
                if (o == null) throw new FormatException(at + " must be an object with name and app");
                string name = Text(o["name"]), app = Text(o["app"]);
                if (name == "") throw new FormatException(at + " needs a name");
                if (app == "") throw new FormatException(at + " needs an app (package id or link)");
                try { HaMediaPlayer.TvActivityFor(app); }
                catch (MediaException) { throw new FormatException(at + ".app must be an Android package id or an http(s), market, plex or vnd.youtube link"); }
                res.Add(new TvAppConfig { Name = name, App = app });
            }
            return res;
        }

        private static string Text(JToken t) { return t == null || t.Type != JTokenType.String ? "" : ((string)t).Trim(); }

        private static void ReadStringList(JToken tok, List<string> target, string label)
        {
            if (tok == null || tok.Type == JTokenType.Null) return;
            var arr = tok as JArray;
            if (arr == null) throw new FormatException(label + " must be an array of strings");
            foreach (var item in arr)
            {
                if (item.Type != JTokenType.String) throw new FormatException(label + " must contain only strings");
                string s = ((string)item).Trim();
                if (s != "") target.Add(s);
            }
        }

        private static string S(JObject o, string k) { var v = o[k]; return v == null || v.Type == JTokenType.Null ? "" : (string)v; }
    }

    /// <summary>Parsed players.json: the players plus the optional automatic Home Assistant section.</summary>
    public sealed class PlayersFile
    {
        public List<PlayerConfig> Players = new List<PlayerConfig>();
        /// <summary>Entries of kind "sonosLineIn": not players, see <see cref="LineInSource"/>.</summary>
        public List<LineInSource> Sources = new List<LineInSource>();
        public HaAutoPlayers Auto;
    }

    public sealed class HaAutoPlayers
    {
        /// <summary>Home Assistant entity registry platforms, lower case ("sonos", "linkplay", "cast"...).</summary>
        public List<string> Platforms = new List<string>();
        public List<string> Exclude = new List<string>();
        public bool IncludeUnavailable;
        public string LibraryPlayer;
    }

    /// <summary>One media_player as Home Assistant lists it (state + entity registry), for <see cref="PlayersConfig.ExpandAuto"/>.</summary>
    public sealed class HaMediaPlayerInfo
    {
        public string EntityId = "", Name = "", Platform = "", State = "";
        public bool Disabled;
    }

    /// <summary>What Plexamp reports about itself in /player/timeline/poll (music timeline only).</summary>
    public sealed class TimelineInfo
    {
        public string State = "stopped", RatingKey = "", PlayQueueId = "", PlayQueueItemId = "";
        public long TimeMs, DurationMs;
        public bool Shuffle; public int Repeat; public double? Volume;

        public static TimelineInfo Parse(string xml)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            XDocument d;
            try { d = XDocument.Parse(xml); } catch (Exception) { return null; }
            XElement tl = null;
            foreach (var e in d.Descendants("Timeline")) { if ((string)e.Attribute("type") == "music") { tl = e; break; } }
            var t = new TimelineInfo();
            if (tl == null) return t;   // reachable, nothing playing
            string st = (string)tl.Attribute("state") ?? "stopped";
            t.State = st == "playing" || st == "buffering" ? "playing" : st == "paused" ? "paused" : "stopped";
            t.TimeMs = L(tl, "time"); t.DurationMs = L(tl, "duration");
            t.RatingKey = (string)tl.Attribute("ratingKey") ?? "";
            t.PlayQueueId = (string)tl.Attribute("playQueueID") ?? ""; t.PlayQueueItemId = (string)tl.Attribute("playQueueItemID") ?? "";
            t.Shuffle = (string)tl.Attribute("shuffle") == "1";
            int rp; int.TryParse((string)tl.Attribute("repeat"), out rp); t.Repeat = rp;
            double v; if (double.TryParse((string)tl.Attribute("volume"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) t.Volume = Math.Max(0, Math.Min(1, v / 100.0));
            return t;
        }

        private static long L(XElement e, string a) { long v; return long.TryParse((string)e.Attribute(a), out v) ? v : 0; }
    }

    public static class Backoff
    {
        /// <summary>Delay after the n-th consecutive failure: 5 s, 10, 20, 40, then 60 s.</summary>
        public static int DelayMs(int failures)
        {
            if (failures < 1) failures = 1;
            long d = 5000L << Math.Min(failures - 1, 5);
            return (int)Math.Min(60000, d);
        }
    }
}
