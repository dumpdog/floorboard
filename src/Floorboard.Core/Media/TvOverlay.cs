using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>Resolved now-playing overlay produced from TV companion entities (active app + Plex / Plezy / Jellyfin / Cast rich media).</summary>
    public sealed class TvOverlayResult
    {
        /// <summary>"playing", "paused", "stopped" (the streaming box is off), or null to preserve the primary speaker's playback state.</summary>
        public string State;
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        /// <summary>Raw entity_picture value to pass through HaMediaPlayer.ArtUrlFor.</summary>
        public string ArtUrlRaw = "";
        public long DurationMs;
        public long? PositionMs;
        public string PositionUpdatedAt = "";
        public string AppId = "";
        public string AppName = "";
        /// <summary>True when the foreground app is a screensaver or the launcher: the TV is on but nothing is being watched (STATE-BUS v1.15 "tvIdle").</summary>
        public bool Idle;
        /// <summary>Companion media_player.* that takes play / pause / stop / next / prev / seek while the overlay is active (never a remote.*); "" = the primary speaker.</summary>
        public string TransportEntityId = "";
        /// <summary>That companion's Home Assistant supported_features bitmask.</summary>
        public int TransportFeatures;
    }

    /// <summary>
    /// Pure resolution of Android TV / Shield TV companion now-playing overlays for a Home Assistant speaker.
    /// When TV mode is active but every matched app entity is off, standby or unavailable, the result is stopped and idle. Otherwise the priority is: (1) active rich media entity (Plex, Plezy, Jellyfin), (2) active app entity
    /// (Cast rich metadata, else active app ID / name / current_activity), (3) fallback to the primary speaker's own fields.
    /// </summary>
    public static class TvOverlay
    {
        /// <summary>True when the TV companion overlay should apply for the primary speaker's current HA state.</summary>
        public static bool IsTvActive(TvCompanionConfig tv, JObject primaryState)
        {
            if (tv == null || primaryState == null) return false;
            string hs = Str(primaryState["state"]).Trim().ToLowerInvariant();
            if (hs == "" || hs == "unavailable" || hs == "unknown" || hs == "off" || hs == "standby") return false;

            string when = string.IsNullOrWhiteSpace(tv.When) ? "tv" : tv.When.Trim().ToLowerInvariant();
            if (when == "always") return true;

            var a = primaryState["attributes"] as JObject;
            string source = Str(a, "source").Trim();
            if (source != "")
            {
                if (tv.Sources != null && tv.Sources.Count > 0)
                {
                    foreach (var s in tv.Sources)
                        if (!string.IsNullOrWhiteSpace(s) && string.Equals(source, s.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (string.Equals(source, "TV", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            string contentId = Str(a, "media_content_id").Trim();
            if (contentId.StartsWith("x-sonos-htastream:", StringComparison.OrdinalIgnoreCase)) return true;

            string title = Str(a, "media_title").Trim();
            string artist = Str(a, "media_artist").Trim();
            if (string.Equals(title, "TV", StringComparison.OrdinalIgnoreCase) && artist == "") return true;

            return false;
        }

        /// <summary>Resolve the TV overlay for the given primary speaker state and companion entity states; returns null when inactive or nothing active is found.</summary>
        public static TvOverlayResult Resolve(TvCompanionConfig tv, JObject primaryState, IReadOnlyDictionary<string, JObject> companionStates)
        {
            if (!IsTvActive(tv, primaryState) || companionStates == null || companionStates.Count == 0) return null;

            var appMatches = MatchPatterns(tv.AppEntities, companionStates);

            // Every app entity (streaming box, remote) that exists is off, standby or unavailable: the box is off. A media server session (Plex, Jellyfin)
            // or the speaker's TV input can linger in "playing" for a minute, which must not keep the transport and the elapsed timer running.
            if (appMatches.Count > 0 && !appMatches.Any(kv => IsAwake(kv.Value)))
                return new TvOverlayResult { State = "stopped", Idle = true };

            var activeApp = FindActiveApp(appMatches);

            // 1. Active rich media entity (Plex, Plezy, Jellyfin, Emby): prefer playing/buffering over paused, then pattern order.
            var mediaMatches = MatchPatterns(tv.MediaEntities, companionStates);
            KeyValuePair<string, JObject>? bestMedia = null;
            int bestMediaRank = 0;
            foreach (var kv in mediaMatches)
            {
                int rank = PlaybackRank(Str(kv.Value["state"]));
                if (rank > bestMediaRank)
                {
                    bestMediaRank = rank;
                    bestMedia = kv;
                }
            }
            if (bestMedia.HasValue)
            {
                return WithTransport(BuildRichMediaOverlay(bestMedia.Value.Key, bestMedia.Value.Value, activeApp), bestMedia, appMatches);
            }

            // The app that is really in front: remote.* current_activity or an androidtv media_player app_id (a package name). A stale PAUSED Cast session of
            // another app (a podcast left paused in Spotify) must not hide it. null = no foreground information at all.
            var foreground = FindForeground(appMatches);

            // 2a. Active app entity with its own rich media metadata (e.g. Cast media_player playing Spotify/YouTube with media_title).
            KeyValuePair<string, JObject>? bestCast = null;
            int bestCastRank = 0;
            foreach (var kv in appMatches)
            {
                if (!kv.Key.StartsWith("media_player.", StringComparison.OrdinalIgnoreCase)) continue;
                int rank = PlaybackRank(Str(kv.Value["state"]));
                if (rank <= bestCastRank) continue;
                var a = kv.Value["attributes"] as JObject;
                string title = Str(a, "media_title").Trim();
                if (!HasRichTitle(title, a)) continue;
                if (rank < 2 && foreground != null && !SameApp(foreground, Str(a, "app_id").Trim(), Str(a, "app_name").Trim())) continue;
                bestCastRank = rank;
                bestCast = kv;
            }
            if (bestCast.HasValue)
            {
                return WithTransport(BuildAppRichOverlay(bestCast.Value.Value, activeApp), bestCast, appMatches);
            }

            // 2b. First awake app entity with a non-empty app_id, app_name, or current_activity.
            if (activeApp != null)
            {
                var front = foreground ?? activeApp;
                var kind = IdleKind(front.Item1);
                if (kind != 0)
                {
                    bool saver = kind == 1;
                    return WithTransport(new TvOverlayResult
                    {
                        State = null,
                        Title = saver ? front.Item2 : "",
                        Idle = true,
                        AppId = saver ? front.Item1 : "",
                        AppName = saver ? front.Item2 : ""
                    }, null, appMatches);
                }
                return WithTransport(new TvOverlayResult
                {
                    State = null,
                    Title = activeApp.Item2,
                    Artist = "TV",
                    Album = "",
                    ArtUrlRaw = "",
                    DurationMs = 0,
                    PositionMs = null,
                    AppId = activeApp.Item1,
                    AppName = activeApp.Item2
                }, null, appMatches);
            }

            // 3. Fallback: keep primary speaker's own fields.
            return null;
        }

        /// <summary>1 = screensaver (Aerial Views, Android TV ambient mode), 2 = launcher / home screen, 0 = a real app.</summary>
        public static int IdleKind(string appId)
        {
            string low = (appId ?? "").Trim().ToLowerInvariant();
            if (low == "com.neilturner.aerialviews" || low == "com.google.android.backdrop" || low == "com.google.android.apps.tv.dreamx") return 1;
            if (low == "com.google.android.tvlauncher" || low == "com.google.android.apps.tv.launcherx" || low == "com.google.android.leanbacklauncher" || low == "com.android.tv.launcher") return 2;
            return 0;
        }

        /// <summary>The entity id of the first reachable remote.* behind the TV's appEntities (the Android TV Remote), "" when there is none.</summary>
        public static string FindRemote(TvCompanionConfig tv, IReadOnlyDictionary<string, JObject> companionStates)
        {
            if (tv == null || companionStates == null) return "";
            string firstOff = "";
            foreach (var kv in MatchPatterns(tv.AppEntities, companionStates))
            {
                if (!kv.Key.StartsWith("remote.", StringComparison.OrdinalIgnoreCase)) continue;
                string st = Str(kv.Value["state"]).Trim().ToLowerInvariant();
                if (st == "unavailable" || st == "unknown" || st == "") continue;
                if (st != "off" && st != "standby") return kv.Key;
                if (firstOff == "") firstOff = kv.Key;
            }
            return firstOff;
        }

        private static Tuple<string, string> FindForeground(List<KeyValuePair<string, JObject>> appMatches)
        {
            foreach (var kv in appMatches)
            {
                if (!IsAwake(kv.Value)) continue;
                var a = kv.Value["attributes"] as JObject;
                string id = "";
                if (kv.Key.StartsWith("remote.", StringComparison.OrdinalIgnoreCase)) id = Str(a, "current_activity").Trim();
                else if (IsMediaPlayer(kv.Key)) { id = Str(a, "app_id").Trim(); if (id.IndexOf('.') < 0) id = ""; }   // a Cast receiver id (CAD366A1) is not a foreground package
                if (id != "") return Tuple.Create(id, FriendlyAppName(id, ""));
            }
            return null;
        }

        private static bool SameApp(Tuple<string, string> foreground, string appId, string appName)
        {
            if (appId != "" && string.Equals(appId, foreground.Item1, StringComparison.OrdinalIgnoreCase)) return true;
            string f = FriendlyAppName(appId, appName);
            return f != "" && string.Equals(f, foreground.Item2, StringComparison.OrdinalIgnoreCase);
        }

        // Home Assistant MediaPlayerEntityFeature: PAUSE=1, SEEK=2, PREVIOUS_TRACK=16, NEXT_TRACK=32, STOP=4096, PLAY=16384.
        private static bool HasTransport(int feat) { return (feat & (1 | 2 | 16 | 32 | 4096 | 16384)) != 0; }

        private static int FeaturesOf(JObject obj) { var a = obj["attributes"] as JObject; return a == null ? 0 : IntVal(a["supported_features"]) ?? 0; }

        private static TvOverlayResult WithTransport(TvOverlayResult result, KeyValuePair<string, JObject>? preferred, IEnumerable<KeyValuePair<string, JObject>> appMatches)
        {
            var c = FindTransportCompanion(preferred, appMatches);
            if (c.HasValue)
            {
                result.TransportEntityId = c.Value.Key;
                result.TransportFeatures = FeaturesOf(c.Value.Value);
            }
            return result;
        }

        /// <summary>The metadata entity when it can control playback (passive Plex / Plezy observers cannot), else a playing or paused app media_player, else the first awake one.</summary>
        private static KeyValuePair<string, JObject>? FindTransportCompanion(KeyValuePair<string, JObject>? preferred, IEnumerable<KeyValuePair<string, JObject>> appMatches)
        {
            if (preferred.HasValue && IsMediaPlayer(preferred.Value.Key) && HasTransport(FeaturesOf(preferred.Value.Value)))
            {
                string st = Str(preferred.Value.Value["state"]).Trim().ToLowerInvariant();
                if (st != "off" && st != "unavailable" && st != "unknown") return preferred;
            }
            KeyValuePair<string, JObject>? best = null;
            int bestRank = -1;
            foreach (var kv in appMatches)
            {
                if (!IsMediaPlayer(kv.Key) || !IsAwake(kv.Value) || !HasTransport(FeaturesOf(kv.Value))) continue;
                int rank = PlaybackRank(Str(kv.Value["state"]));
                if (rank > bestRank)
                {
                    bestRank = rank;
                    best = kv;
                }
            }
            return best;
        }

        private static bool IsMediaPlayer(string entityId) { return entityId.StartsWith("media_player.", StringComparison.OrdinalIgnoreCase); }

        /// <summary>Map known Android TV package IDs to clean display names, falling back to appName or a cleaned last package segment.</summary>
        public static string FriendlyAppName(string appId, string appName)
        {
            string id = (appId ?? "").Trim();
            string name = (appName ?? "").Trim();
            string low = id.ToLowerInvariant();

            if (low == "com.plexapp.android") return "Plex";
            if (low.IndexOf("plezy", StringComparison.Ordinal) >= 0 || name.IndexOf("plezy", StringComparison.OrdinalIgnoreCase) >= 0) return "Plezy";
            if (low == "org.jellyfin.androidtv" || low.StartsWith("org.jellyfin.", StringComparison.Ordinal)) return "Jellyfin";
            if (low == "com.netflix.ninja") return "Netflix";
            if (low == "com.google.android.youtube.tv") return "YouTube";
            if (low == "com.google.android.youtube.tvmusic") return "YouTube Music";
            if (low == "com.teamsmart.videomanager.tv" || low.StartsWith("com.liskovsoft.smarttubetv", StringComparison.Ordinal)) return "SmartTube";
            if (low == "com.disney.disneyplus") return "Disney+";
            if (low == "com.amazon.amazonvideo.livingroom") return "Prime Video";
            if (low == "com.apple.atve.androidtv.appletv") return "Apple TV";
            if (low == "com.spotify.tv.android") return "Spotify";
            if (low == "tv.twitch.android.app") return "Twitch";
            if (low == "com.hbo.hbonow" || low == "com.wbd.stream") return "Max";
            if (low == "org.xbmc.kodi") return "Kodi";
            if (low == "com.neilturner.aerialviews") return "Aerial Views";
            if (low == "com.google.android.tvlauncher" || low == "com.google.android.apps.tv.launcherx") return "Android TV";

            if (name != "") return name;
            if (id == "") return "";

            string[] parts = id.Split('.');
            string seg = "";
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                if (!string.IsNullOrWhiteSpace(parts[i])) { seg = parts[i].Trim(); break; }
            }
            if (seg == "") return id;
            seg = seg.Replace('_', ' ').Replace('-', ' ').Trim();
            if (seg.Length == 0) return id;
            return char.ToUpperInvariant(seg[0]) + (seg.Length > 1 ? seg.Substring(1) : "");
        }

        private static TvOverlayResult BuildRichMediaOverlay(string entityId, JObject obj, Tuple<string, string> activeApp)
        {
            var a = obj["attributes"] as JObject ?? new JObject();
            string st = Str(obj["state"]).Trim().ToLowerInvariant();
            var inferred = InferService(entityId, a);

            string appId = activeApp != null ? activeApp.Item1 : inferred.Item1;
            string appName = activeApp != null ? activeApp.Item2 : inferred.Item2;
            string serviceDisplay = inferred.Item2;
            if (string.Equals(serviceDisplay, "Plex", StringComparison.OrdinalIgnoreCase) && activeApp != null && string.Equals(activeApp.Item2, "Plezy", StringComparison.OrdinalIgnoreCase))
                serviceDisplay = "Plezy";

            string title = Str(a, "media_title").Trim();
            if (title == "") title = Str(a, "app_name").Trim();
            if (title == "") title = serviceDisplay != "" ? serviceDisplay : appName;

            string libTitle = Str(a, "media_library_title").Trim();
            string artist = FormatSubtitle(a, serviceDisplay != "" ? serviceDisplay : libTitle);

            string album = Str(a, "media_album_name").Trim();
            if (album == "") album = libTitle;
            if (album == "") album = serviceDisplay;

            double? dur = Dbl(a["media_duration"]);
            double? pos = Dbl(a["media_position"]);

            return new TvOverlayResult
            {
                State = st == "playing" || st == "buffering" ? "playing" : "paused",
                Title = title,
                Artist = artist,
                Album = album,
                ArtUrlRaw = Str(a, "entity_picture").Trim(),
                DurationMs = dur.HasValue ? (long)Math.Round(Math.Max(0, dur.Value) * 1000) : 0,
                PositionMs = pos.HasValue ? (long?)Math.Round(Math.Max(0, pos.Value) * 1000) : null,
                PositionUpdatedAt = Str(a, "media_position_updated_at").Trim(),
                AppId = appId ?? "",
                AppName = appName ?? ""
            };
        }

        private static TvOverlayResult BuildAppRichOverlay(JObject obj, Tuple<string, string> activeApp)
        {
            var a = obj["attributes"] as JObject ?? new JObject();
            string st = Str(obj["state"]).Trim().ToLowerInvariant();
            string appId = Str(a, "app_id").Trim();
            string appName = Str(a, "app_name").Trim();
            string friendly = FriendlyAppName(appId, appName);
            if (appId == "" && activeApp != null && (friendly == "" || string.Equals(activeApp.Item2, friendly, StringComparison.OrdinalIgnoreCase)))
            {
                appId = activeApp.Item1;
                if (friendly == "") friendly = activeApp.Item2;
            }

            double? dur = Dbl(a["media_duration"]);
            double? pos = Dbl(a["media_position"]);

            return new TvOverlayResult
            {
                State = st == "playing" || st == "buffering" ? "playing" : "paused",
                Title = Str(a, "media_title").Trim(),
                Artist = FormatSubtitle(a, ""),
                Album = Str(a, "media_album_name").Trim(),
                ArtUrlRaw = Str(a, "entity_picture").Trim(),
                DurationMs = dur.HasValue ? (long)Math.Round(Math.Max(0, dur.Value) * 1000) : 0,
                PositionMs = pos.HasValue ? (long?)Math.Round(Math.Max(0, pos.Value) * 1000) : null,
                PositionUpdatedAt = Str(a, "media_position_updated_at").Trim(),
                AppId = appId,
                AppName = friendly
            };
        }

        private static Tuple<string, string> FindActiveApp(List<KeyValuePair<string, JObject>> appMatches)
        {
            foreach (var kv in appMatches)
            {
                if (!IsAwake(kv.Value)) continue;
                var a = kv.Value["attributes"] as JObject;
                string appId = Str(a, "app_id").Trim();
                string appName = Str(a, "app_name").Trim();
                string activity = Str(a, "current_activity").Trim();
                if (appId == "" && activity != "") appId = activity;
                if (appId == "" && appName == "") continue;
                string friendly = FriendlyAppName(appId, appName);
                if (friendly != "" || appId != "") return Tuple.Create(appId, friendly);
            }
            return null;
        }

        private static Tuple<string, string> InferService(string entityId, JObject attrs)
        {
            string id = (entityId ?? "").ToLowerInvariant();
            string appId = Str(attrs, "app_id").Trim();
            string appName = Str(attrs, "app_name").Trim();
            string friendlyName = Str(attrs, "friendly_name").Trim();
            string combined = (id + " " + appId + " " + appName + " " + friendlyName).ToLowerInvariant();

            if (combined.IndexOf("jellyfin", StringComparison.Ordinal) >= 0) return Tuple.Create("org.jellyfin.androidtv", "Jellyfin");
            if (combined.IndexOf("plezy", StringComparison.Ordinal) >= 0) return Tuple.Create("com.plezy.app", "Plezy");
            if (combined.IndexOf("plex", StringComparison.Ordinal) >= 0) return Tuple.Create("com.plexapp.android", "Plex");
            if (combined.IndexOf("emby", StringComparison.Ordinal) >= 0) return Tuple.Create("tv.emby.embyatv", "Emby");

            string friendly = FriendlyAppName(appId, appName);
            return Tuple.Create(appId, friendly);
        }

        private static string FormatSubtitle(JObject attrs, string fallback)
        {
            string series = Str(attrs, "media_series_title").Trim();
            if (series != "")
            {
                int? season = IntVal(attrs["media_season"]);
                int? episode = IntVal(attrs["media_episode"]);
                if (season.HasValue && season.Value >= 0 && episode.HasValue && episode.Value >= 0)
                    return string.Format(CultureInfo.InvariantCulture, "{0} \u00B7 S{1:00}E{2:00}", series, season.Value, episode.Value);
                if (episode.HasValue && episode.Value >= 0)
                    return string.Format(CultureInfo.InvariantCulture, "{0} \u00B7 E{1:00}", series, episode.Value);
                return series;
            }
            string artist = Str(attrs, "media_artist").Trim();
            if (artist != "") return artist;
            return fallback ?? "";
        }

        private static bool HasRichTitle(string title, JObject attrs)
        {
            if (string.IsNullOrEmpty(title)) return false;
            if (string.Equals(title, "TV", StringComparison.OrdinalIgnoreCase)) return false;
            string appId = Str(attrs, "app_id").Trim();
            string appName = Str(attrs, "app_name").Trim();
            string friendly = FriendlyAppName(appId, appName);
            if (appName != "" && string.Equals(title, appName, StringComparison.OrdinalIgnoreCase)) return false;
            if (friendly != "" && string.Equals(title, friendly, StringComparison.OrdinalIgnoreCase)) return false;
            if (appId != "" && string.Equals(title, appId, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static bool IsAwake(JObject obj)
        {
            if (obj == null) return false;
            string st = Str(obj["state"]).Trim().ToLowerInvariant();
            return st != "" && st != "unavailable" && st != "unknown" && st != "off" && st != "standby";
        }

        private static int PlaybackRank(string state)
        {
            string st = (state ?? "").Trim().ToLowerInvariant();
            if (st == "playing" || st == "buffering") return 2;
            if (st == "paused") return 1;
            return 0;
        }

        private static List<KeyValuePair<string, JObject>> MatchPatterns(List<string> patterns, IReadOnlyDictionary<string, JObject> states)
        {
            var res = new List<KeyValuePair<string, JObject>>();
            if (patterns == null || patterns.Count == 0 || states == null || states.Count == 0) return res;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, JObject>> ordered = null;
            foreach (var raw in patterns)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string p = raw.Trim();
                if (p.IndexOf('*') < 0)
                {
                    JObject direct;
                    if (states.TryGetValue(p, out direct))
                    {
                        if (direct != null && seen.Add(p)) res.Add(new KeyValuePair<string, JObject>(p, direct));
                        continue;
                    }
                }
                if (ordered == null) ordered = states.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
                Regex rx = HaLink.CompileGlob(p);
                foreach (var kv in ordered)
                {
                    if (kv.Value == null) continue;
                    if (rx.IsMatch(kv.Key) && seen.Add(kv.Key)) res.Add(kv);
                }
            }
            return res;
        }

        private static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? "" : t.Type == JTokenType.String ? (string)t : t.ToString(); }
        private static string Str(JObject o, string k) { return o == null ? "" : Str(o[k]); }

        private static double? Dbl(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t;
            double d;
            return t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : (double?)null;
        }

        private static int? IntVal(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type == JTokenType.Integer) return (int)t;
            if (t.Type == JTokenType.Float)
            {
                double d = (double)t;
                return Math.Abs(d - Math.Round(d)) < 0.0001 ? (int)Math.Round(d) : (int?)null;
            }
            int v;
            return t.Type == JTokenType.String && int.TryParse(((string)t).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : (int?)null;
        }
    }
}
