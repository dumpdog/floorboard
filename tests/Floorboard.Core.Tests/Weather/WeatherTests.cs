using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Floorboard.Core;
using Floorboard.Core.Ha;
using Newtonsoft.Json.Linq;
using Xunit;
using Floorboard.Core.Tests.Ha;

namespace Floorboard.Core.Tests.Weather
{
    public class WeatherTests
    {
        static JToken Answer(string type)
        {
            switch (type)
            {
                case "get_states": return new JArray(
                    HaFx.S("light.lamp", "off", new { friendly_name = "Lamp" }),
                    HaFx.S("weather.forecast_testville", "rainy", new { friendly_name = "Testville", temperature = 7.14, temperature_unit = "°C", humidity = 94, wind_speed = 5.43, wind_speed_unit = "km/h", pressure = 1003.2, pressure_unit = "hPa", supported_features = 3 }),
                    HaFx.S("weather.basic", "sunny", new { friendly_name = "Basic", temperature = 70, supported_features = 0 }),
                    HaFx.S("weather.hidden_one", "sunny", new { friendly_name = "Hidden", temperature = 1, supported_features = 0 }));
                case "config/area_registry/list": return JArray.Parse("[{\"area_id\":\"hall\",\"name\":\"Hall\"}]");
                case "config/device_registry/list": return new JArray();
                case "config/entity_registry/list": return JArray.Parse("[{\"entity_id\":\"light.lamp\",\"area_id\":\"hall\"}]");
                case "get_config": return JObject.Parse("{\"unit_system\":{\"temperature\":\"°F\"}}");
            }
            return JValue.CreateNull();
        }

        sealed class Rig : IDisposable
        {
            public HaSource Ha; public FakeHaSocket Sock; public CancellationTokenSource Cts = new CancellationTokenSource(); public Task Run;
            public static async Task<Rig> Start(Action<HaOptions> cfg = null)
            {
                var r = new Rig();
                var o = new HaOptions { Url = "http://ha.local:8123", Token = "tok", ReconnectMin = TimeSpan.FromMilliseconds(20), ReloadDelay = TimeSpan.FromMilliseconds(20) };
                o.SocketFactory = () => { var s = new FakeHaSocket { Answer = Answer }; r.Sock = s; return s; };
                if (cfg != null) cfg(o);
                r.Ha = HaSource.Create(o); r.Run = r.Ha.RunAsync(r.Cts.Token);
                Assert.True(await HaTests.Until(() => r.Ha.IsUp));
                return r;
            }
            public void Dispose() { Cts.Cancel(); try { Run.Wait(2000); } catch (Exception) { } }
            public void Forecast(string type, JArray items)
            {
                int id = (int)Sock.Subs.First(s => (string)s["forecast_type"] == type && (string)s["entity_id"] == "weather.forecast_testville")["id"];
                Sock.Push(new JObject { ["id"] = id, ["type"] = "event", ["event"] = new JObject { ["forecast"] = items, ["type"] = type } }.ToString());
            }
        }

        [Fact]
        public async Task MapsWeatherEntitiesWithoutAnAreaAndSubscribesForecasts()
        {
            using (var r = await Rig.Start())
            {
                var w = r.Ha.Model.Weather;
                Assert.Equal(new[] { "Basic", "Hidden", "Testville" }, w.Select(x => x.Name).OrderBy(x => x).ToArray());
                Assert.Equal(new[] { "Hall" }, r.Ha.Model.Rooms.Select(x => x.Name).ToArray());   // weather never creates "Unassigned"
                var t = w.First(x => x.Name == "Testville");
                Assert.Equal("rainy", t.Condition); Assert.Equal(7.1, t.Temperature); Assert.Equal("°C", t.Unit); Assert.Equal(94, t.Humidity);
                Assert.Equal(5.4, t.WindSpeed); Assert.Equal("km/h", t.WindUnit); Assert.Equal("hPa", t.PressureUnit);
                Assert.Equal("°F", w.First(x => x.Name == "Basic").Unit);   // falls back to the HA unit system
                Assert.True(await HaTests.Until(() => r.Sock.Subs.Count == 2));   // only the entity with forecast support
                Assert.Equal(new[] { "daily", "hourly" }, r.Sock.Subs.Select(s => (string)s["forecast_type"]).OrderBy(x => x).ToArray());
                Assert.All(r.Sock.Subs, s => Assert.Equal("weather.forecast_testville", (string)s["entity_id"]));
                var j = JObject.Parse(Wire.Snapshot(r.Ha.Model));
                Assert.Equal(3, ((JArray)j["weather"]).Count);
            }
        }

        [Fact]
        public async Task ForecastEventsFillDailyAndHourlyAndAreCapped()
        {
            using (var r = await Rig.Start())
            {
                Assert.True(await HaTests.Until(() => r.Sock.Subs.Count == 2));
                var deltas = new List<Delta>(); r.Ha.Model.Changed += (s, d) => { lock (deltas) deltas.AddRange(d); };
                var days = new JArray(Enumerable.Range(0, 10).Select(i => new JObject { ["datetime"] = "2026-12-" + (8 + i).ToString("00") + "T00:00:00+00:00", ["condition"] = "cloudy", ["temperature"] = 8.0 + i, ["templow"] = 2.04, ["precipitation"] = 1.25, ["precipitation_probability"] = 40 }));
                r.Forecast("daily", days);
                Assert.True(await HaTests.Until(() => r.Ha.Model.Weather.First(x => x.Name == "Testville").Daily.Count == 7));
                var hours = new JArray(Enumerable.Range(0, 48).Select(i => new JObject { ["datetime"] = "2026-12-08T" + (i % 24).ToString("00") + ":00:00+00:00", ["condition"] = "rainy", ["temperature"] = 6.5, ["precipitation_probability"] = 80 }));
                r.Forecast("hourly", hours);
                Assert.True(await HaTests.Until(() => r.Ha.Model.Weather.First(x => x.Name == "Testville").Hourly.Count == 24));
                var t = r.Ha.Model.Weather.First(x => x.Name == "Testville");
                Assert.Equal(8.0, t.Daily[0]["high"]); Assert.Equal(2.0, t.Daily[0]["low"]); Assert.Equal("cloudy", t.Daily[0]["condition"]);
                Assert.Equal(40.0, t.Daily[0]["precipitationProbability"]);
                Assert.Equal(6.5, t.Hourly[0]["temperature"]);
                lock (deltas) { Assert.Contains(deltas, d => d.Kind == "weather" && d.Prop == "daily"); Assert.Contains(deltas, d => d.Kind == "weather" && d.Prop == "hourly"); }
                var snap = Newtonsoft.Json.JsonConvert.DeserializeObject<JObject>(Wire.Snapshot(r.Ha.Model), new Newtonsoft.Json.JsonSerializerSettings { DateParseHandling = Newtonsoft.Json.DateParseHandling.None });
                var tj = ((JArray)snap["weather"]).First(x => (string)x["name"] == "Testville");
                Assert.Equal(7, ((JArray)tj["daily"]).Count); Assert.Equal("2026-12-08T00:00:00+00:00", (string)tj["daily"][0]["time"]);
                // a state change keeps the forecasts and sends only the changed current values
                lock (deltas) deltas.Clear();
                r.Sock.Push(new JObject { ["type"] = "event", ["event"] = new JObject { ["event_type"] = "state_changed", ["data"] = new JObject { ["entity_id"] = "weather.forecast_testville", ["new_state"] = HaFx.S("weather.forecast_testville", "cloudy", new { friendly_name = "Testville", temperature = 7.14, temperature_unit = "°C", humidity = 94, wind_speed = 5.43, wind_speed_unit = "km/h", pressure = 1003.2, pressure_unit = "hPa", supported_features = 3 }, "2026-12-07T02:00:00+00:00") } } }.ToString());
                Assert.True(await HaTests.Until(() => { lock (deltas) return deltas.Count > 0; }));
                lock (deltas) { Assert.Single(deltas); Assert.Equal("condition", deltas[0].Prop); }
                Assert.Equal(7, r.Ha.Model.Weather.First(x => x.Name == "Testville").Daily.Count);
            }
        }

        [Fact]
        public async Task ExcludeGlobHidesWeather()
        {
            using (var r = await Rig.Start(o => o.Exclude.Add("weather.hidden_*")))
            {
                Assert.DoesNotContain(r.Ha.Model.Weather, x => x.Name == "Hidden");
                Assert.Equal(2, r.Ha.Model.Weather.Count);
            }
        }
    }
}
