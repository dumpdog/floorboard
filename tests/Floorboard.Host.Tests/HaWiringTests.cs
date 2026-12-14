using System;
using System.IO;
using System.Linq;
using Floorboard.Core.Media;
using Floorboard.Host;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Host.Tests
{
    public class HaWiringTests
    {
        [Fact]
        public void OnModelReady_links_configured_ha_players_to_their_media_rooms()
        {
            string token = Path.GetTempFileName();
            try
            {
                File.WriteAllText(token, "not-a-real-token");
                using (var src = (HaWiring)HaWiring.CreateHaSource(new Config { HaTokenFile = token }, s => { }))
                using (var hook = PlayerHubHook.Create("[]", _ => null, null))
                {
                    hook.Configs.Add(new PlayerConfig { Id = "den-speaker", Kind = "ha", EntityId = "media_player.speaker" });
                    hook.Configs.Add(new PlayerConfig { Id = "amp", Kind = "plexamp" });
                    src.OnModelReady(hook);
                    src.Source.Apply(
                        new JArray(new JObject { ["entity_id"] = "media_player.speaker", ["state"] = "idle", ["attributes"] = new JObject() }),
                        JArray.Parse("[{\"area_id\":\"den\",\"name\":\"Den\"}]"), new JArray(),
                        JArray.Parse("[{\"entity_id\":\"media_player.speaker\",\"area_id\":\"den\"}]"), null);
                    Assert.Equal("den-speaker", src.Source.Model.Media.Single().PlayerId);
                }
            }
            finally { File.Delete(token); }
        }
    }
}
