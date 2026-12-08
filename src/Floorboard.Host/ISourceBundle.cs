using System;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;

namespace Floorboard.Host
{
    /// <summary>
    /// One data source behind the panel: the engine whose HomeModel the state bus serves (and which executes commands), the optional
    /// climate service, and a background loop. HaWiring and CrestronWiring each return one; Program does not care which.
    /// </summary>
    public interface ISourceBundle : IDisposable
    {
        /// <summary>"ha" or "crestron"</summary>
        string Name { get; }
        IHomeControl Engine { get; }
        /// <summary>May be null (the bus then answers climate commands with an error).</summary>
        IClimateControl Climate { get; }
        /// <summary>Connect, load the model and keep it live. Returns when <paramref name="ct"/> is cancelled. Must not throw for a down source: report it in <see cref="Health"/> and retry.</summary>
        Task RunAsync(CancellationToken ct);
        /// <summary>Called once the model has been loaded: sources that link their inputs to native players do it here.</summary>
        void OnModelReady(Floorboard.Core.Media.PlayerHubHook players);
        /// <summary>One status line for GET /status.</summary>
        string Health();
    }
}
