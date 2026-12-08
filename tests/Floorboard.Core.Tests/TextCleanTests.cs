using Floorboard.Core;
using Floorboard.Core.Media;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Core.Tests
{
    public class TextCleanTests
    {
        [Fact]
        public void Strips_invisible_and_control_characters_and_trims()
        {
            Assert.Equal("Caldera", TextClean.Name("Caldera­"));
            Assert.Equal("AB", TextClean.Name("﻿ A​B‏\u0007 "));
            Assert.Equal("Zoe", TextClean.Name("‮Zo⁠e"));
            Assert.Equal("Café ÷", TextClean.Name("Café ÷"));   // real letters stay
            Assert.Equal("", TextClean.Name(null));
        }

        [Fact]
        public void Player_json_uses_it()
        {
            var p = new PlayerState { Id = "x", Name = "Plex​amp", Title = "T­" };
            Assert.Equal("Plexamp", (string)p.ToJson()["name"]);
            Assert.Equal("T", (string)p.ToJson()["title"]);
            Assert.Equal("A", (string)new BrowseItem { Title = "A­ " }.ToJson()["title"]);
        }
    }
}
