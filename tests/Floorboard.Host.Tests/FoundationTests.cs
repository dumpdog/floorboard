using System;
using System.IO;
using System.Linq;
using Floorboard.Host;
using Floorboard.Host.Admin;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Host.Tests
{
    public class OriginCheckTests
    {
        [Theory]
        [InlineData(null, "192.0.2.10:8095", true)]
        [InlineData("", "192.0.2.10:8095", true)]
        [InlineData("http://192.0.2.10:8095", "192.0.2.10:8095", true)]
        [InlineData("https://192.0.2.10:8095", "192.0.2.10:8095", true)]
        [InlineData("http://panel.local", "panel.local", true)]
        [InlineData("https://panel.local", "panel.local", true)]
        [InlineData("http://evil.example", "192.0.2.10:8095", false)]
        [InlineData("http://192.0.2.10:9999", "192.0.2.10:8095", false)]
        [InlineData("null", "192.0.2.10:8095", false)]
        [InlineData("file://", "192.0.2.10:8095", false)]
        [InlineData("javascript:alert(1)", "192.0.2.10:8095", false)]
        [InlineData("not a url", "192.0.2.10:8095", false)]
        [InlineData("http://192.0.2.10:8095", "", false)]
        public void DefaultOriginPolicy(string origin, string host, bool expected)
        {
            Assert.Equal(expected, Csrf.CheckOrigin(origin, host));
        }

        [Fact]
        public void AllowedOriginsExtendsSameHost()
        {
            var allowed = new[] { "http://localhost:5173", "https://panel.example.com/" };
            Assert.True(Csrf.CheckOrigin("http://localhost:5173", "192.0.2.10:8095", allowed));
            Assert.True(Csrf.CheckOrigin("https://panel.example.com", "192.0.2.10:8095", allowed));
            Assert.False(Csrf.CheckOrigin("http://panel.example.com", "192.0.2.10:8095", allowed));
            Assert.False(Csrf.CheckOrigin("null", "192.0.2.10:8095", allowed));
        }
    }

    public class ActionPinTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "fb-pin-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (Exception) { } }

        [Fact]
        public void SetVerifyClearAndRedactsSecret()
        {
            string file = Path.Combine(_dir, "secrets", "action-pin");
            var pin = new ActionPin(file, 1000);
            Assert.False(pin.IsSet);
            Assert.Null(pin.Verify("192.0.2.1", null)); // not required when unset

            Assert.NotNull(pin.Set("123")); // too short
            Assert.Null(pin.Set("4829"));
            Assert.True(pin.IsSet);
            Assert.DoesNotContain("4829", File.ReadAllText(file));

            Assert.Equal("PIN required", pin.Verify("192.0.2.1", ""));
            Assert.Equal("wrong PIN", pin.Verify("192.0.2.1", "0000"));
            Assert.Null(pin.Verify("192.0.2.1", "4829"));

            Assert.Null(pin.Clear());
            Assert.False(pin.IsSet);
            Assert.Null(pin.Verify("192.0.2.1", null));
        }

        [Fact]
        public void PerClientAndGlobalLockoutPreventBruteForce()
        {
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var pin = new ActionPin(Path.Combine(_dir, "secrets", "action-pin"), 1000, () => now);
            Assert.Null(pin.Set("9021"));

            // 5 failures lock out client A
            for (int i = 0; i < 4; i++) Assert.Equal("wrong PIN", pin.Verify("192.0.2.1", "1111"));
            Assert.Contains("too many wrong PIN attempts", pin.Verify("192.0.2.1", "1111"));
            Assert.Contains("too many wrong PIN attempts", pin.Verify("192.0.2.1", "9021")); // locked even with right PIN

            // Different clients still hit global lockout at 15 total failures
            for (int i = 0; i < 10; i++) pin.Verify("192.0.2." + (10 + i), "2222");
            Assert.Contains("too many wrong PIN attempts", pin.Verify("192.0.2.99", "9021"));

            // After lockout window expires, valid PIN works again
            now = now.AddMinutes(6);
            Assert.Null(pin.Verify("192.0.2.1", "9021"));
        }

        [Fact]
        public void ConfigDefaultsDenyUnlockAndOpenAccess()
        {
            var cfg = Config.Defaults(_dir);
            Assert.False(cfg.AllowUnlock);
            Assert.False(cfg.AllowOpenAccess);
            Assert.True(cfg.AllowArm);
            Assert.True(cfg.AllowDisarm);
            Assert.Empty(cfg.AllowedOrigins);
            Assert.Empty(cfg.HaActions);
            Assert.Empty(cfg.HaConfirmActions);

            var errs = ConfigEditor.Parse(new JObject
            {
                ["security"] = new JObject
                {
                    ["allowUnlock"] = true,
                    ["allowOpenAccess"] = true,
                    ["allowedOrigins"] = new JArray("http://localhost:5173/"),
                },
                ["ha"] = new JObject
                {
                    ["actions"] = new JArray("script.tv_*"),
                    ["confirmActions"] = new JArray("script.goodnight"),
                }
            }, out var edit);
            Assert.Empty(errs);
            Assert.True(edit.AllowUnlock);
            Assert.True(edit.AllowOpenAccess);
            Assert.Equal(new[] { "http://localhost:5173" }, edit.AllowedOrigins);
            Assert.Equal(new[] { "script.tv_*" }, edit.HaActions);
            Assert.Equal(new[] { "script.goodnight" }, edit.HaConfirmActions);
        }
    }
}
