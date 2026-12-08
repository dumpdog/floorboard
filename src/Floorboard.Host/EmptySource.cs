using System;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;

namespace Floorboard.Host
{
    /// <summary>A source with an empty model: the server starts, serves the panel and floor plans, and says why there is nothing to show.</summary>
    public sealed class EmptySource : ISourceBundle, IHomeControl
    {
        private readonly string _why;
        public EmptySource(string name, string why, Action<string> log) { Name = name; _why = why; Model = new HomeModel(); }

        public string Name { get; private set; }
        public HomeModel Model { get; private set; }
        public IHomeControl Engine { get { return this; } }
        public IClimateControl Climate { get { return null; } }
        public Task RunAsync(CancellationToken ct) { return Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => { }); }
        public string Health() { return "EMPTY (" + _why + ")"; }
        public void OnModelReady(Floorboard.Core.Media.PlayerHubHook players) { }
        public void Dispose() { }

        static Task No() { throw new FloorboardException("no source connected"); }
        public Task SetLightLevelAsync(int id, double level01, CancellationToken ct) { return No(); }
        public Task LightOnAsync(int id, CancellationToken ct) { return No(); }
        public Task LightOffAsync(int id, CancellationToken ct) { return No(); }
        public Task RecallSceneAsync(int id, CancellationToken ct) { return No(); }
        public Task MediaPowerAsync(int id, bool on, CancellationToken ct) { return No(); }
        public Task SelectSourceAsync(int id, int sourceId, CancellationToken ct) { return No(); }
        public Task SetVolumeAsync(int id, double volume01, CancellationToken ct) { return No(); }
        public Task MuteAsync(int id, CancellationToken ct) { return No(); }
        public Task UnmuteAsync(int id, CancellationToken ct) { return No(); }
    }
}
