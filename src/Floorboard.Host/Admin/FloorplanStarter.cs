using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Floorboard.Core.Floorplan;
using Floorboard.Core.Ha;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host.Admin
{
    public sealed class StarterPlanResult
    {
        public bool Ok;
        public string Error;
        public long Rev;
        public JArray Floors = new JArray();
        public int Rooms, Devices;
        public static StarterPlanResult Fail(string e) { return new StarterPlanResult { Error = e }; }
    }

    public sealed class MatchSvgResult
    {
        public bool Ok;
        public string Error;
        public long Rev;
        public string FloorId = "", File = "", ViewBox = "";
        public JArray MatchedRooms = new JArray();
        public JArray UnmatchedAreas = new JArray();
        public static MatchSvgResult Fail(string e) { return new MatchSvgResult { Error = e }; }
    }

    /// <summary>
    /// Multi-floor starter SVG generator, sample-plan detector, and custom SVG room auto-matcher for the setup wizard.
    /// </summary>
    public static class FloorplanStarter
    {
        public static readonly HashSet<string> MappedDomains = new HashSet<string>(StringComparer.Ordinal)
        {
            "light", "fan", "lock", "cover", "climate", "media_player", "scene", "camera", "alarm_control_panel", "binary_sensor"
        };

        private static readonly HashSet<string> MediaAppPlatforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "plex", "jellyfin", "emby" };

        private static readonly HashSet<string> TvPlatforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "androidtv_remote", "androidtv", "apple_tv", "webostv", "samsungtv", "roku", "braviatv", "vizio", "firetv", "shield" };

        private static readonly string[] TvKeywords =
        { "shield", "chromecast", "apple_tv", "appletv", "firetv", "webostv", "samsungtv", "braviatv", "androidtv", "roku" };

        private static readonly Regex TvWord = new Regex(@"(^|[^a-z0-9])tv([^a-z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly HashSet<string> StructuralGroupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "rooms", "walls", "doors", "fixtures", "labels", "openings", "furniture", "background", "outline", "exterior", "layer1", "icons", "lights" };

        /// <summary>True when floorplan.json has only one floor and its SVG ends with sample-house.svg.</summary>
        public static bool IsSamplePlan(FloorplanStore fps)
        {
            if (fps == null) return false;
            try
            {
                var bytes = fps.Read(FloorplanStore.JsonName);
                if (bytes == null || bytes.Length == 0) return false;
                var o = JObject.Parse(Encoding.UTF8.GetString(bytes));
                var floors = o["floors"] as JArray;
                if (floors == null || floors.Count != 1) return false;
                var svg = (string)(floors[0] as JObject)?["svg"] ?? "";
                return svg.EndsWith("sample-house.svg", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        /// <summary>Classify a media_player entity into "speaker", "tv", or "media_app".</summary>
        public static string ClassifyMediaPlayer(HaEntityInfo e)
        {
            if (e == null) return "speaker";
            string plat = (e.Platform ?? "").Trim();
            string eid = (e.EntityId ?? "").Trim();
            string name = (e.Name ?? "").Trim();

            if (MediaAppPlatforms.Contains(plat)
                || eid.IndexOf("plex", StringComparison.OrdinalIgnoreCase) >= 0
                || eid.IndexOf("jellyfin", StringComparison.OrdinalIgnoreCase) >= 0
                || eid.IndexOf("emby", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "media_app";
            }

            if (TvPlatforms.Contains(plat)) return "tv";
            foreach (var kw in TvKeywords)
            {
                if (eid.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return "tv";
            }
            if (TvWord.IsMatch(eid) || TvWord.IsMatch(name)) return "tv";

            return "speaker";
        }

        /// <summary>Build a slug suitable for SVG element IDs and floor file names.</summary>
        public static string Slug(string s, string fallback = "item")
        {
            string raw = (s ?? "").Trim().ToLowerInvariant();
            string clean = Regex.Replace(raw, @"[^a-z0-9]+", "-").Trim('-');
            if (clean.Length > 40) clean = clean.Substring(0, 40).Trim('-');
            if (clean.Length == 0 || !char.IsLetterOrDigit(clean[0])) return fallback;
            return clean;
        }

        private static string FloorFileId(string rawId, string fallbackName, HashSet<string> used)
        {
            string baseId = Slug(string.IsNullOrWhiteSpace(rawId) ? fallbackName : rawId, "floor");
            if (baseId == FloorplanStore.JsonUrlName) baseId = "floor-plan";
            string id = baseId;
            int n = 2;
            while (!used.Add(id))
            {
                string suffix = "-" + n++;
                int max = Math.Max(1, 40 - suffix.Length);
                id = (baseId.Length > max ? baseId.Substring(0, max).TrimEnd('-') : baseId) + suffix;
            }
            return id;
        }

        private static string DefaultShortLabel(int level)
        {
            if (level < 0) return level == -1 ? "B" : "B" + Math.Abs(level);
            if (level == 0) return "G";
            return level.ToString(CultureInfo.InvariantCulture);
        }

        private sealed class FloorBucket
        {
            public string HaFloorId = "";
            public string Id = "";
            public string Name = "";
            public int Level;
            public string Short = "";
            public List<string> RoomNames = new List<string>();
        }

        private sealed class RoomBox
        {
            public string Name;
            public string SvgId;
            public int X, Y, W, H;
        }

        /// <summary>Generate a multi-floor architectural starter plan from an HA snapshot and save SVGs + floorplan.json.</summary>
        public static StarterPlanResult Generate(FloorplanStore fps, HaSnapshot snap, IEnumerable<string> excludePatterns, bool replaceSample = true)
        {
            if (fps == null) return StarterPlanResult.Fail("floorplan store is not available");
            if (snap == null) return StarterPlanResult.Fail("Home Assistant snapshot is not available");

            var exclude = excludePatterns != null ? excludePatterns.ToList() : new List<string>();
            var activeEntities = snap.Entities
                .Where(e => !e.Disabled && MappedDomains.Contains(e.Domain) && !GlobRules.Matches(exclude, e.EntityId))
                .ToList();

            var areasWithEntities = new HashSet<string>(
                activeEntities.Where(e => !string.IsNullOrEmpty(e.Area)).Select(e => e.Area),
                StringComparer.OrdinalIgnoreCase);

            var allAreas = snap.AreaDetails != null && snap.AreaDetails.Count > 0
                ? snap.AreaDetails.Where(a => !string.IsNullOrWhiteSpace(a.Name)).ToList()
                : snap.Areas.Where(a => !string.IsNullOrWhiteSpace(a))
                    .Select(a => new HaAreaInfo { AreaId = Slug(a, "room"), Name = a, FloorId = "" })
                    .ToList();

            var buckets = new List<FloorBucket>();
            var usedFloorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (snap.Floors != null && snap.Floors.Count > 0)
            {
                var orderedFloors = snap.Floors
                    .OrderBy(f => f.Level ?? 0)
                    .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(FloorplanStore.MaxFloors)
                    .ToList();

                var byHaId = new Dictionary<string, FloorBucket>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in orderedFloors)
                {
                    int lvl = Math.Max(FloorplanStore.MinLevel, Math.Min(FloorplanStore.MaxLevel, f.Level ?? 0));
                    string name = string.IsNullOrWhiteSpace(f.Name) ? f.FloorId : f.Name.Trim();
                    var b = new FloorBucket
                    {
                        HaFloorId = f.FloorId ?? "",
                        Id = FloorFileId(f.FloorId, name, usedFloorIds),
                        Name = name,
                        Level = lvl,
                        Short = DefaultShortLabel(lvl),
                    };
                    buckets.Add(b);
                    if (!string.IsNullOrEmpty(b.HaFloorId) && !byHaId.ContainsKey(b.HaFloorId))
                        byHaId[b.HaFloorId] = b;
                }

                var unassignedAreas = new List<string>();
                foreach (var a in allAreas.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    FloorBucket target;
                    if (!string.IsNullOrEmpty(a.FloorId) && byHaId.TryGetValue(a.FloorId, out target))
                    {
                        if (!target.RoomNames.Contains(a.Name, StringComparer.OrdinalIgnoreCase))
                            target.RoomNames.Add(a.Name);
                    }
                    else
                    {
                        if (!unassignedAreas.Contains(a.Name, StringComparer.OrdinalIgnoreCase))
                            unassignedAreas.Add(a.Name);
                    }
                }

                if (unassignedAreas.Count > 0)
                {
                    var ground = buckets.FirstOrDefault(b => b.Level == 0)
                        ?? buckets.FirstOrDefault(b => string.Equals(b.Id, "ground", StringComparison.OrdinalIgnoreCase))
                        ?? buckets.First();
                    foreach (var name in unassignedAreas)
                        if (!ground.RoomNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                            ground.RoomNames.Add(name);
                }

                foreach (var b in buckets)
                {
                    if (b.RoomNames.Count == 0) b.RoomNames.Add(b.Name);
                }
            }
            else
            {
                var chosen = allAreas.Where(a => areasWithEntities.Contains(a.Name)).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                if (chosen.Count == 0) chosen = allAreas.Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                if (chosen.Count == 0) chosen.Add("Main Room");

                buckets.Add(new FloorBucket
                {
                    Id = FloorFileId("ground", "Main Floor", usedFloorIds),
                    Name = "Main Floor",
                    Level = 0,
                    Short = "G",
                    RoomNames = chosen,
                });
            }

            var floorsArr = new JArray();
            var roomsArr = new JArray();
            var devicesArr = new JArray();
            var summaryFloors = new JArray();
            const string viewBox = "0 0 1000 640";

            foreach (var b in buckets)
            {
                var boxes = LayoutRooms(b.RoomNames);
                string svg = BuildArchitecturalSvg(b.Name, boxes);
                string svgFile = b.Id + ".svg";
                var svgRes = fps.SaveSvg(svgFile, svg);
                if (!svgRes.Ok) return StarterPlanResult.Fail("failed to save " + svgFile + ": " + svgRes.Error);

                var floorObj = new JObject
                {
                    ["id"] = b.Id,
                    ["name"] = b.Name,
                    ["level"] = b.Level,
                    ["svg"] = "floorplans/" + svgFile,
                    ["viewBox"] = viewBox,
                };
                if (!string.IsNullOrEmpty(b.Short) && b.Short.Length <= 3) floorObj["short"] = b.Short;
                floorsArr.Add(floorObj);

                int floorRooms = 0;
                foreach (var box in boxes)
                {
                    if (roomsArr.Count >= FloorplanStore.MaxRooms) break;
                    roomsArr.Add(new JObject
                    {
                        ["floorId"] = b.Id,
                        ["svgId"] = box.SvgId,
                        ["roomName"] = box.Name,
                    });
                    floorRooms++;

                    PlaceRoomDevices(devicesArr, b.Id, box, activeEntities);
                }

                summaryFloors.Add(new JObject
                {
                    ["id"] = b.Id,
                    ["name"] = b.Name,
                    ["level"] = b.Level,
                    ["svg"] = "floorplans/" + svgFile,
                    ["rooms"] = floorRooms,
                });
            }

            var doc = new JObject
            {
                ["version"] = 1,
                ["floors"] = floorsArr,
                ["rooms"] = roomsArr,
                ["devices"] = devicesArr,
            };

            var saveRes = fps.Save(doc.ToString(Formatting.Indented) + "\n");
            if (!saveRes.Ok) return StarterPlanResult.Fail(saveRes.Error);

            long rev = saveRes.Rev;
            if (replaceSample && fps.Resolve("sample-house.svg") != null && !fps.ReferencedSvgs().Contains("sample-house.svg"))
            {
                var del = fps.DeleteSvg("sample-house.svg");
                if (del.Ok) rev = del.Rev;
            }

            return new StarterPlanResult
            {
                Ok = true,
                Rev = rev,
                Floors = summaryFloors,
                Rooms = roomsArr.Count,
                Devices = devicesArr.Count,
            };
        }

        private static List<RoomBox> LayoutRooms(List<string> roomNames)
        {
            const int ox = 40, oy = 40, ow = 920, oh = 560;
            int n = Math.Max(1, roomNames.Count);
            int rows;
            if (n <= 2) rows = 1;
            else if (n <= 6) rows = 2;
            else rows = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(n * 0.65)));

            int basePerRow = n / rows;
            int extra = n % rows;

            var boxes = new List<RoomBox>(n);
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int idx = 0;

            for (int r = 0; r < rows; r++)
            {
                int cols = basePerRow + (r < extra ? 1 : 0);
                int y0 = oy + (int)Math.Round(oh * (double)r / rows);
                int y1 = r == rows - 1 ? oy + oh : oy + (int)Math.Round(oh * (double)(r + 1) / rows);
                int rh = Math.Max(1, y1 - y0);

                for (int c = 0; c < cols && idx < roomNames.Count; c++, idx++)
                {
                    int x0 = ox + (int)Math.Round(ow * (double)c / cols);
                    int x1 = c == cols - 1 ? ox + ow : ox + (int)Math.Round(ow * (double)(c + 1) / cols);
                    int rw = Math.Max(1, x1 - x0);

                    string name = roomNames[idx];
                    string baseSlug = "room-" + Slug(name, "area");
                    string svgId = baseSlug;
                    int suffix = 2;
                    while (!usedIds.Add(svgId)) svgId = baseSlug + "-" + suffix++;

                    boxes.Add(new RoomBox { Name = name, SvgId = svgId, X = x0, Y = y0, W = rw, H = rh });
                }
            }
            return boxes;
        }

        private static string BuildArchitecturalSvg(string floorName, List<RoomBox> boxes)
        {
            XNamespace ns = SvgSanitizer.SvgNs;
            var roomsGroup = new XElement(ns + "g", new XAttribute("id", "rooms"));
            foreach (var b in boxes)
            {
                roomsGroup.Add(new XElement(ns + "rect",
                    new XAttribute("id", b.SvgId),
                    new XAttribute("class", "room"),
                    new XAttribute("x", b.X),
                    new XAttribute("y", b.Y),
                    new XAttribute("width", b.W),
                    new XAttribute("height", b.H),
                    new XAttribute("fill", "#191c23"),
                    new XAttribute("stroke", "none")));
            }

            var wallsGroup = new XElement(ns + "g",
                new XAttribute("id", "walls"),
                new XAttribute("fill", "none"),
                new XAttribute("stroke", "#4a5160"),
                new XAttribute("stroke-linejoin", "miter"),
                new XAttribute("stroke-linecap", "butt"),
                new XAttribute("pointer-events", "none"));

            wallsGroup.Add(new XElement(ns + "polyline",
                new XAttribute("stroke-width", "10"),
                new XAttribute("points", "40,40 960,40 960,600 40,600 40,40")));

            // Horizontal row dividers
            var hLines = boxes.Select(b => b.Y).Where(y => y > 40 && y < 600).Distinct().OrderBy(y => y);
            foreach (int y in hLines)
            {
                wallsGroup.Add(new XElement(ns + "line",
                    new XAttribute("stroke-width", "6"),
                    new XAttribute("x1", 40), new XAttribute("y1", y),
                    new XAttribute("x2", 960), new XAttribute("y2", y)));
            }

            // Vertical dividers per row
            var seenVert = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in boxes)
            {
                int right = b.X + b.W;
                if (right > 40 && right < 960)
                {
                    string key = right + ":" + b.Y + ":" + (b.Y + b.H);
                    if (seenVert.Add(key))
                    {
                        wallsGroup.Add(new XElement(ns + "line",
                            new XAttribute("stroke-width", "6"),
                            new XAttribute("x1", right), new XAttribute("y1", b.Y),
                            new XAttribute("x2", right), new XAttribute("y2", b.Y + b.H)));
                    }
                }
            }

            int fontSize = boxes.Count > 8 ? 16 : 20;
            var labelsGroup = new XElement(ns + "g",
                new XAttribute("id", "labels"),
                new XAttribute("class", "labels"),
                new XAttribute("fill", "#939cab"),
                new XAttribute("font-family", "Segoe UI, Roboto, sans-serif"),
                new XAttribute("font-size", fontSize));

            foreach (var b in boxes)
            {
                int lx = b.X + Math.Min(18, Math.Max(8, b.W / 12));
                int ly = b.Y + Math.Min(34, Math.Max(20, b.H / 5));
                labelsGroup.Add(new XElement(ns + "text",
                    new XAttribute("x", lx),
                    new XAttribute("y", ly),
                    b.Name));
            }

            var root = new XElement(ns + "svg",
                new XAttribute("viewBox", "0 0 1000 640"),
                new XAttribute("width", "1000"),
                new XAttribute("height", "640"),
                new XElement(ns + "title", floorName),
                roomsGroup,
                wallsGroup,
                labelsGroup);

            return root.ToString(SaveOptions.None);
        }

        private static void PlaceRoomDevices(JArray devicesArr, string floorId, RoomBox box, List<HaEntityInfo> activeEntities)
        {
            var inRoom = activeEntities.Where(e => string.Equals(e.Area, box.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (inRoom.Count == 0) return;

            var lights = inRoom.Where(e => e.Domain == "light").Take(3).ToList();
            var thermostat = inRoom.FirstOrDefault(e => e.Domain == "climate");
            var media = inRoom.Where(e => e.Domain == "media_player")
                .OrderBy(e => ClassifyMediaPlayer(e) == "speaker" ? 0 : 1)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            int padX = Math.Min(32, Math.Max(12, box.W / 8));
            int padY = Math.Min(32, Math.Max(12, box.H / 8));
            int minX = box.X + padX, maxX = Math.Max(minX, box.X + box.W - padX);
            int minY = box.Y + padY, maxY = Math.Max(minY, box.Y + box.H - padY);

            Func<double, int> clampX = v => Math.Max(minX, Math.Min(maxX, (int)Math.Round(v)));
            Func<double, int> clampY = v => Math.Max(minY, Math.Min(maxY, (int)Math.Round(v)));

            for (int i = 0; i < lights.Count && devicesArr.Count < FloorplanStore.MaxDevices; i++)
            {
                double fx = (i + 1.0) / (lights.Count + 1.0);
                int x = clampX(box.X + box.W * fx);
                int y = clampY(box.Y + box.H * 0.50);
                devicesArr.Add(new JObject
                {
                    ["kind"] = "light",
                    ["name"] = string.IsNullOrWhiteSpace(lights[i].Name) ? lights[i].EntityId : lights[i].Name,
                    ["x"] = x,
                    ["y"] = y,
                    ["floorId"] = floorId,
                });
            }

            var fan = inRoom.FirstOrDefault(e => e.Domain == "fan");
            if (fan != null && devicesArr.Count < FloorplanStore.MaxDevices)
            {
                devicesArr.Add(new JObject
                {
                    ["kind"] = "fan",
                    ["name"] = string.IsNullOrWhiteSpace(fan.Name) ? fan.EntityId : fan.Name,
                    ["x"] = clampX(box.X + box.W * 0.50),
                    ["y"] = clampY(box.Y + box.H * 0.22),
                    ["floorId"] = floorId,
                });
            }

            if (thermostat != null && devicesArr.Count < FloorplanStore.MaxDevices)
            {
                int x = clampX(box.X + box.W * 0.78);
                int y = clampY(box.Y + box.H * 0.78);
                devicesArr.Add(new JObject
                {
                    ["kind"] = "thermostat",
                    ["name"] = string.IsNullOrWhiteSpace(thermostat.Name) ? thermostat.EntityId : thermostat.Name,
                    ["x"] = x,
                    ["y"] = y,
                    ["floorId"] = floorId,
                });
            }

            if (media != null && devicesArr.Count < FloorplanStore.MaxDevices)
            {
                int x = clampX(box.X + box.W * 0.25);
                int y = clampY(box.Y + box.H * 0.78);
                devicesArr.Add(new JObject
                {
                    ["kind"] = "media",
                    ["name"] = string.IsNullOrWhiteSpace(media.Name) ? media.EntityId : media.Name,
                    ["x"] = x,
                    ["y"] = y,
                    ["floorId"] = floorId,
                });
            }
        }

        /// <summary>Normalize a room name or SVG id for case-insensitive fuzzy matching.</summary>
        public static string NormalizeRoomKey(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            string v = s.Trim().ToLowerInvariant();
            if (v.StartsWith("room-", StringComparison.Ordinal)) v = v.Substring(5);
            else if (v.StartsWith("room_", StringComparison.Ordinal)) v = v.Substring(5);
            v = Regex.Replace(v, @"[^a-z0-9]+", " ").Trim();
            return v;
        }

        private static string CompactKey(string norm)
        {
            return string.IsNullOrEmpty(norm) ? "" : norm.Replace(" ", "");
        }

        /// <summary>Sanitize and save a custom SVG, auto-match its room element IDs against HA areas, and update floorplan.json.</summary>
        public static MatchSvgResult MatchAndSaveSvg(FloorplanStore fps, string name, string svg, string floorId, string floorName, int level, string shortLabel, bool replaceSample, IEnumerable<string> haAreas)
        {
            if (fps == null) return MatchSvgResult.Fail("floorplan store is not available");
            if (level < FloorplanStore.MinLevel || level > FloorplanStore.MaxLevel)
                return MatchSvgResult.Fail("level must be between " + FloorplanStore.MinLevel + " and " + FloorplanStore.MaxLevel);

            shortLabel = (shortLabel ?? "").Trim();
            if (shortLabel != "" && (shortLabel.Length > 3 || shortLabel.Any(char.IsControl)))
                return MatchSvgResult.Fail("shortLabel must be 1 to 3 characters");

            name = (name ?? "").Trim();
            if (name == "" && !string.IsNullOrWhiteSpace(floorId)) name = Slug(floorId, "ground") + ".svg";
            if (name != "" && !name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) name += ".svg";
            if (name.EndsWith(".SVG", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 4) + ".svg";

            bool wasSample = IsSamplePlan(fps);
            var svgRes = fps.SaveSvg(name, svg);
            if (!svgRes.Ok) return MatchSvgResult.Fail(svgRes.Error);

            XDocument doc;
            try
            {
                var savedBytes = fps.Read(name);
                doc = XDocument.Parse(Encoding.UTF8.GetString(savedBytes));
            }
            catch (Exception ex) { return MatchSvgResult.Fail("could not parse saved SVG: " + ex.Message); }

            string viewBox = (doc.Root?.Attribute("viewBox")?.Value ?? "").Trim();
            string fid = string.IsNullOrWhiteSpace(floorId) ? Slug(Path.GetFileNameWithoutExtension(name), "ground") : Slug(floorId, "ground");
            string fname = string.IsNullOrWhiteSpace(floorName) ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(fid.Replace('-', ' ')) : floorName.Trim();

            var areas = (haAreas ?? Enumerable.Empty<string>())
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var areaByNorm = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var areaByCompact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in areas)
            {
                string nk = NormalizeRoomKey(a);
                if (nk != "" && !areaByNorm.ContainsKey(nk)) areaByNorm[nk] = a;
                string ck = CompactKey(nk);
                if (ck != "" && !areaByCompact.ContainsKey(ck)) areaByCompact[ck] = a;
            }

            // Scan candidate elements: prefer shapes and explicit room-* IDs first, then groups
            var shapeTags = new HashSet<string>(StringComparer.Ordinal) { "rect", "polygon", "path" };
            var candidates = doc.Root.Descendants()
                .Where(el =>
                {
                    string tag = el.Name.LocalName;
                    if (!shapeTags.Contains(tag) && tag != "g") return false;
                    string id = (el.Attribute("id")?.Value ?? "").Trim();
                    if (id == "") return false;
                    if (tag == "g" && StructuralGroupIds.Contains(id)) return false;
                    return true;
                })
                .Select(el => new
                {
                    Id = el.Attribute("id").Value.Trim(),
                    IsRoomPrefix = el.Attribute("id").Value.Trim().StartsWith("room-", StringComparison.OrdinalIgnoreCase)
                        || el.Attribute("id").Value.Trim().StartsWith("room_", StringComparison.OrdinalIgnoreCase),
                    IsShape = shapeTags.Contains(el.Name.LocalName),
                })
                .OrderByDescending(c => c.IsRoomPrefix)
                .ThenByDescending(c => c.IsShape)
                .ToList();

            var matched = new List<(string SvgId, string RoomName)>();
            var usedSvgIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matchedAreaNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var c in candidates)
            {
                if (!usedSvgIds.Add(c.Id)) continue;
                string nk = NormalizeRoomKey(c.Id);
                if (nk == "") continue;
                string areaName;
                if (!areaByNorm.TryGetValue(nk, out areaName))
                {
                    string ck = CompactKey(nk);
                    if (ck == "" || !areaByCompact.TryGetValue(ck, out areaName)) continue;
                }
                if (!matchedAreaNames.Add(areaName)) continue;
                matched.Add((c.Id, areaName));
            }

            // Load or initialize floorplan.json
            JObject fp;
            try
            {
                var existing = fps.Read(FloorplanStore.JsonName);
                fp = existing != null && existing.Length > 0 ? JObject.Parse(Encoding.UTF8.GetString(existing)) : new JObject { ["version"] = 1 };
            }
            catch (Exception) { fp = new JObject { ["version"] = 1 }; }

            fp["version"] = 1;
            var floors = fp["floors"] as JArray ?? new JArray();
            var rooms = fp["rooms"] as JArray ?? new JArray();
            var devices = fp["devices"] as JArray ?? new JArray();

            if (replaceSample && wasSample)
            {
                floors = new JArray();
                rooms = new JArray();
                devices = new JArray();
            }

            var floorObj = new JObject
            {
                ["id"] = fid,
                ["name"] = fname,
                ["level"] = level,
                ["svg"] = "floorplans/" + name,
            };
            if (viewBox != "") floorObj["viewBox"] = viewBox;
            if (shortLabel != "") floorObj["short"] = shortLabel;

            int existingIdx = -1;
            for (int i = 0; i < floors.Count; i++)
            {
                var fo = floors[i] as JObject;
                if (fo != null && string.Equals((string)fo["id"], fid, StringComparison.Ordinal)) { existingIdx = i; break; }
            }
            if (existingIdx >= 0) floors[existingIdx] = floorObj;
            else floors.Add(floorObj);

            // Replace rooms belonging to this floorId with the newly matched rooms
            var keptRooms = new JArray();
            foreach (var r in rooms)
            {
                var ro = r as JObject;
                if (ro != null && !string.Equals((string)ro["floorId"], fid, StringComparison.Ordinal))
                    keptRooms.Add(ro);
            }
            foreach (var m in matched)
            {
                keptRooms.Add(new JObject
                {
                    ["floorId"] = fid,
                    ["svgId"] = m.SvgId,
                    ["roomName"] = m.RoomName,
                });
            }

            fp["floors"] = floors;
            fp["rooms"] = keptRooms;
            fp["devices"] = devices;

            var fpRes = fps.Save(fp.ToString(Formatting.Indented) + "\n");
            if (!fpRes.Ok) return MatchSvgResult.Fail(fpRes.Error);

            long rev = fpRes.Rev;
            if (replaceSample && wasSample && !string.Equals(name, "sample-house.svg", StringComparison.OrdinalIgnoreCase)
                && fps.Resolve("sample-house.svg") != null && !fps.ReferencedSvgs().Contains("sample-house.svg"))
            {
                var del = fps.DeleteSvg("sample-house.svg");
                if (del.Ok) rev = del.Rev;
            }

            return new MatchSvgResult
            {
                Ok = true,
                Rev = rev,
                FloorId = fid,
                File = name,
                ViewBox = viewBox,
                MatchedRooms = new JArray(matched.Select(m => new JObject { ["svgId"] = m.SvgId, ["roomName"] = m.RoomName })),
                UnmatchedAreas = new JArray(areas.Where(a => !matchedAreaNames.Contains(a))),
            };
        }
    }
}
