using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Floorboard.Core.Media
{
    /// <summary>The native media players the host controls directly (STATE-BUS.md: entity "player", commands "player.*", messages "browse").</summary>
    public interface IPlayerHub : IDisposable
    {
        /// <summary>Snapshot copies of every player, for the "players" array of a snapshot message.</summary>
        IReadOnlyList<PlayerState> Players { get; }

        /// <summary>Real changes only, k="player". Raised on a worker thread; keep handlers short.</summary>
        event Action<IReadOnlyList<PlayerDelta>> Changed;

        /// <summary>Complete wire messages the hub wants sent to the panel: browse results and errors (carry reqId).</summary>
        event Action<JObject> Message;

        /// <summary>player.transport / player.mode / player.browse / player.play (and the optional player.volume). Never throws: failures raise an error Message.</summary>
        Task HandleAsync(JObject cmd);

        /// <summary>Art for /api/art/{playerId}/{hash}; null when unknown.</summary>
        Task<ArtResult> GetArtAsync(string playerId, string hash);

        void Start();
        void Stop();
    }

    public sealed class ArtResult
    {
        public byte[] Bytes;
        public string ContentType = "image/png";
    }

    /// <summary>
    /// A player change. Delta.Id in Model.cs is an int, player ids are strings ("plexamp-1"), so players have their own delta type;
    /// <see cref="ToJson"/> gives the change object for the wire: {"k":"player","id":"plexamp-1","prop":"title","value":"..."}.
    /// </summary>
    public sealed class PlayerDelta
    {
        public string Id; public string Prop; public object Value;
        public string Kind { get { return "player"; } }
        public JObject ToJson()
        {
            return new JObject { ["k"] = "player", ["id"] = Id, ["prop"] = Prop, ["value"] = Value == null ? JValue.CreateNull() : JToken.FromObject(Value) };
        }
        public override string ToString() { return "player " + Id + " " + Prop + "=" + (Value == null ? "null" : Value.ToString()); }
    }

    public sealed class PlayerState
    {
        public string Id = "", Name = "", Kind = "plexamp";
        public bool Online;
        public string State = "stopped";
        public string Title = "", Artist = "", Album = "", ArtUrl = "";
        public string AppId = "", AppName = "";
        /// <summary>STATE-BUS v1.16: id and icon of the line-in source this player is playing ("" = none; the title is then the source's name).</summary>
        public string SourceId = "", SourceIcon = "";
        /// <summary>v1.15: the TV is on a screensaver or the launcher (nothing watched). HasRemote: an Android TV remote.* entity can take player.tvKey / player.tvLaunch.</summary>
        public bool TvIdle, HasRemote;
        public long DurationMs, PositionMs, PositionAt;
        public bool Shuffle;
        public string Repeat = "off";
        public bool CanNext, CanPrev;
        public double? Volume;

        /// <summary>v1.24: app shortcuts of the TV remote (null = the panel's own list, empty = none) and the speaker's sound settings (null = none).</summary>
        public List<TvAppConfig> TvApps;
        public List<PlayerAudioSetting> Audio;

        public PlayerState Clone()
        {
            var c = (PlayerState)MemberwiseClone();
            if (TvApps != null) c.TvApps = TvApps.Select(a => new TvAppConfig { Name = a.Name, App = a.App }).ToList();
            if (Audio != null) c.Audio = Audio.Select(a => a.Clone()).ToList();
            return c;
        }

        /// <summary>Everything except positionMs / positionAt, which have their own send rule (seek, track change, every 10 s). tvApps is only there when configured, audio only when there is a setting.</summary>
        public IDictionary<string, object> Props()
        {
            var d = new Dictionary<string, object>
            {
                { "name", TextClean.Name(Name) }, { "kind", Kind }, { "online", Online }, { "state", State }, { "title", TextClean.Name(Title) }, { "artist", TextClean.Name(Artist) }, { "album", TextClean.Name(Album) },
                { "artUrl", ArtUrl }, { "appId", AppId ?? "" }, { "appName", TextClean.Name(AppName) }, { "sourceId", SourceId ?? "" }, { "sourceIcon", SourceIcon ?? "" }, { "durationMs", DurationMs }, { "shuffle", Shuffle }, { "repeat", Repeat }, { "canNext", CanNext }, { "canPrev", CanPrev },
                { "volume", Volume }, { "tvIdle", TvIdle }, { "hasRemote", HasRemote }
            };
            if (TvApps != null) d["tvApps"] = new JArray(TvApps.Select(a => new JObject { ["name"] = TextClean.Name(a.Name), ["app"] = a.App }));
            if (Audio != null && Audio.Count > 0) d["audio"] = new JArray(Audio.Select(a => a.ToJson()));
            return d;
        }

        public JObject ToJson()
        {
            var j = new JObject { ["id"] = Id };
            foreach (var kv in Props()) j[kv.Key] = kv.Value == null ? JValue.CreateNull() : JToken.FromObject(kv.Value);
            j["positionMs"] = PositionMs; j["positionAt"] = PositionAt;
            return j;
        }
    }

    public sealed class BrowseItem
    {
        public string Title = "", Subtitle = "", ArtUrl = "";
        /// <summary>Optional themed icon name (line-in sources).</summary>
        public string Icon = "";
        /// <summary>folder | artist | album | playlist | track | action | source (v1.16: a line-in source)</summary>
        public string Kind = "folder";
        /// <summary>Path to give player.browse to open this item (null: not openable).</summary>
        public string Path;
        /// <summary>itemKey to give player.play (null: not playable).</summary>
        public string ItemKey;

        public JObject ToJson()
        {
            var j = new JObject { ["title"] = TextClean.Name(Title), ["subtitle"] = TextClean.Name(Subtitle), ["artUrl"] = ArtUrl, ["kind"] = Kind };
            if (!string.IsNullOrEmpty(Icon)) j["icon"] = Icon;
            if (Path != null) j["path"] = Path;
            if (ItemKey != null) j["itemKey"] = ItemKey;
            return j;
        }
    }

    public sealed class BrowseResult
    {
        public string Path = "", Title = "";
        public List<BrowseItem> Items = new List<BrowseItem>();
        public int Total, Start;

        public JObject ToMessage(string playerId, string reqId)
        {
            var arr = new JArray(); foreach (var i in Items) arr.Add(i.ToJson());
            var m = new JObject { ["v"] = 1, ["type"] = "browse", ["player"] = playerId, ["path"] = Path, ["title"] = Title, ["items"] = arr, ["total"] = Total, ["start"] = Start };
            if (reqId != null) m["reqId"] = reqId;
            return m;
        }
    }
}
