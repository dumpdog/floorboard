using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;

namespace Floorboard.Core.Tests
{
    /// <summary>An invented house: 8 rooms, 4 lights, 8 scenes, 5 media rooms (one with volume control and three sources).</summary>
    static class SampleHouse
    {
        public static void Load(HomeModel m)
        {
            m.Replace(new[] { (52515, "Kitchen"), (52457, "Hallway"), (1001, "Whole House"), (52371, "Living Room"), (52434, "Patio"), (53367, "Bedroom"), (52009, "Office"), (52293, "Utility") }
                .Select(r => (Entity)new Room { Id = r.Item1, Name = r.Item2 }));
            m.Replace(new Entity[]
            {
                new Light { Id = 53428, Name = "Under Cabinet LED", RoomId = 52515, Level = 0.2, On = true },
                new Light { Id = 53430, Name = "Kitchen Ceiling", RoomId = 52515 },
                new Light { Id = 53436, Name = "Pantry Light", RoomId = 52515, Online = false },
                new Light { Id = 53530, Name = "Counter Lights", RoomId = 52515, Level = 0.2, On = true },
            });
            m.Replace(new Entity[]
            {
                new Scene { Id = 53006, Name = "All On", Type = "Lighting", RoomId = 1001 }, new Scene { Id = 53007, Name = "All Off", Type = "Lighting", RoomId = 1001 },
                new Scene { Id = 53008, Name = "All On", Type = "Lighting", RoomId = 52515 }, new Scene { Id = 53009, Name = "All Off", Type = "Lighting", RoomId = 52515 },
                new Scene { Id = 53010, Name = "Evening", Type = "Lighting", RoomId = 52515 }, new Scene { Id = 53432, Name = "Lock Front Door", Type = "Lock", RoomId = 52515, Active = true },
                new Scene { Id = 53433, Name = "Unlock Front Door", Type = "Unlock", RoomId = 52515 }, new Scene { Id = 53434, Name = "Lock Whole House", Type = "Lock", RoomId = 1001, Active = true },
            });
            m.Replace(MediaRooms());
        }

        public static List<Entity> MediaRooms()
        {
            Func<int, string, Source> s = (id, n) => new Source { Id = id, Name = n };
            return new List<Entity>
            {
                new MediaRoom { Id = 52009, RoomId = 52009, Name = "Office", Sources = { s(52099, "Smart TV"), s(52418, "Streamer") } },
                new MediaRoom { Id = 52371, RoomId = 52371, Name = "Living Room", Sources = { s(52378, "Smart TV"), s(52422, "Streamer") } },
                new MediaRoom { Id = 52434, RoomId = 52434, Name = "Patio", Power = true, SourceId = 52449, Volume = 0.22, CanVolume = true, CanMute = true, Sources = { s(52443, "Kitchen"), s(52449, "Living Room"), s(52453, "Bedroom") } },
                new MediaRoom { Id = 52457, RoomId = 52457, Name = "Hallway" },
                new MediaRoom { Id = 52515, RoomId = 52515, Name = "Kitchen" },
            };
        }
    }

    /// <summary>A home source for the bus tests: the sample house, and every command recorded as a short string.</summary>
    class FakeHome : IHomeControl
    {
        public HomeModel Model { get; } = new HomeModel();
        public List<string> Writes = new List<string>();
        public bool Fail;
        public FakeHome(bool load = true) { if (load) SampleHouse.Load(Model); }
        Task W(string s) { if (Fail) throw new FloorboardException("boom"); Writes.Add(s); return Task.CompletedTask; }
        public Task SetLightLevelAsync(int id, double level01, CancellationToken ct) { return W("light " + id + " " + level01); }
        public Task LightOnAsync(int id, CancellationToken ct) { return W("on " + id); }
        public Task LightOffAsync(int id, CancellationToken ct) { return W("off " + id); }
        public Task RecallSceneAsync(int id, CancellationToken ct) { return W("scene " + id); }
        public Task MediaPowerAsync(int id, bool on, CancellationToken ct) { return W("power " + id + " " + on); }
        public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct) { return W("src " + id + " " + sourceId); }
        public Task SetVolumeAsync(int id, double volume01, CancellationToken ct) { return W("vol " + id + " " + volume01); }
        public Task MuteAsync(int id, CancellationToken ct) { return W("mute " + id + " True"); }
        public Task UnmuteAsync(int id, CancellationToken ct) { return W("mute " + id + " False"); }
    }

    sealed class FakeGroupHome : FakeHome, IMediaGroupControl
    {
        public Task JoinAsync(int id, int targetId, CancellationToken ct) { Writes.Add("join " + id + " " + targetId); return Task.CompletedTask; }
        public Task LeaveAsync(int id, CancellationToken ct) { Writes.Add("leave " + id); return Task.CompletedTask; }
        public Task GroupVolumeAsync(string groupId, double volume01, CancellationToken ct) { Writes.Add("gvol " + groupId + " " + volume01); return Task.CompletedTask; }
    }

    sealed class FakeClimate : IClimateControl
    {
        public List<string> Calls = new List<string>();
        public Task SetSetpointAsync(int id, string which, double value, CancellationToken ct) { Calls.Add("sp " + id + " " + which + " " + value); return Task.CompletedTask; }
        public Task SetModeAsync(int id, string mode, CancellationToken ct) { Calls.Add("mode " + id + " " + mode); return Task.CompletedTask; }
    }
}
