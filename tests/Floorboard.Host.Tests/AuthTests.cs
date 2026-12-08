using System;
using System.IO;
using Floorboard.Host.Admin;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Floorboard.Host.Tests
{
    public class PasswordTests
    {
        [Fact]
        public void HashesWithSaltAndVerifies()
        {
            var a = PasswordHasher.Hash("correct horse"); var b = PasswordHasher.Hash("correct horse");
            Assert.True(PasswordHasher.Verify("correct horse", a));
            Assert.False(PasswordHasher.Verify("correct horsE", a));
            Assert.NotEqual((string)a["salt"], (string)b["salt"]);
            Assert.NotEqual((string)a["hash"], (string)b["hash"]);
            Assert.Equal("pbkdf2-sha256", (string)a["alg"]);
            Assert.True((int)a["iter"] >= 100000);
            Assert.DoesNotContain("correct horse", a.ToString());
        }

        [Fact]
        public void VerifyIsFalseForGarbage()
        {
            Assert.False(PasswordHasher.Verify("x", null));
            Assert.False(PasswordHasher.Verify("x", new JObject()));
            Assert.False(PasswordHasher.Verify(null, PasswordHasher.Hash("abcdefgh")));
            Assert.False(PasswordHasher.Verify("x", new JObject { ["alg"] = "pbkdf2-sha256", ["iter"] = 5, ["salt"] = "AA==", ["hash"] = "AA==" }));
        }

        [Theory]
        [InlineData(null, false)] [InlineData("", false)] [InlineData("1234567", false)] [InlineData("12345678", true)]
        public void MinimumLength(string pw, bool ok) { Assert.Equal(ok, PasswordHasher.Check(pw) == null); }

        [Fact]
        public void MaximumLength() { Assert.NotNull(PasswordHasher.Check(new string('a', PasswordHasher.MaxLength + 1))); }
    }

    public class AccountTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "fb-acc-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (Exception) { } }

        [Fact]
        public void FirstPasswordThenOnlyChange()
        {
            string f = Path.Combine(_dir, "secrets", "admin.json"); var a = new AdminAccount(f, 1000);
            Assert.False(a.IsSet); Assert.False(a.Verify("whatever1"));
            Assert.NotNull(a.SetInitial("short"));
            Assert.Null(a.SetInitial("long enough pw")); Assert.True(a.IsSet); Assert.True(File.Exists(f));
            Assert.NotNull(a.SetInitial("another long pw"));     // cannot be replaced without the old one
            Assert.True(a.Verify("long enough pw"));
            Assert.DoesNotContain("long enough pw", File.ReadAllText(f));
            Assert.NotNull(a.Change("wrong one!", "brand new pw"));
            Assert.NotNull(a.Change("long enough pw", "short"));
            Assert.Null(a.Change("long enough pw", "brand new pw"));
            Assert.False(a.Verify("long enough pw")); Assert.True(a.Verify("brand new pw"));
        }

        [Fact]
        public void DeletingTheFileResets()
        {
            string f = Path.Combine(_dir, "secrets", "admin.json"); var a = new AdminAccount(f, 1000);
            a.SetInitial("long enough pw"); File.Delete(f);
            Assert.False(a.IsSet); Assert.Null(a.SetInitial("a new password"));
        }

        [Fact]
        public void FileIsOwnerOnlyWhereTheOsHasModes()
        {
            if (OperatingSystem.IsWindows()) return;
            string f = Path.Combine(_dir, "secrets", "admin.json"); new AdminAccount(f, 1000).SetInitial("long enough pw");
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(f));
        }
    }

    public class SessionTests
    {
        [Fact]
        public void CreatesRandomTokensAndExpiresWhenIdle()
        {
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var s = new SessionStore(() => now);
            string t1 = s.Create(), t2 = s.Create();
            Assert.NotEqual(t1, t2); Assert.Equal(43, t1.Length);   // 32 bytes, base64url
            Assert.True(s.Validate(t1));
            now = now.AddHours(11); Assert.True(s.Validate(t1));    // use renews it
            now = now.AddHours(11); Assert.True(s.Validate(t1));
            now = now.AddHours(12).AddMinutes(1); Assert.False(s.Validate(t1));
            Assert.False(s.Validate(t2));                           // idle for 34 h
        }

        [Fact]
        public void RevokeAndUnknown()
        {
            var s = new SessionStore(); var t = s.Create();
            Assert.False(s.Validate("nope")); Assert.False(s.Validate(null)); Assert.False(s.Validate(""));
            s.Revoke(t); Assert.False(s.Validate(t));
            var t2 = s.Create(); s.RevokeAll(); Assert.False(s.Validate(t2));
        }

        [Fact]
        public void KeepsAtMostTwentySessions()
        {
            var s = new SessionStore(); string first = s.Create();
            for (int i = 0; i < 25; i++) s.Create();
            Assert.True(s.Count <= SessionStore.MaxSessions); Assert.False(s.Validate(first));
        }
    }

    public class RateLimiterTests
    {
        [Fact]
        public void BlocksAfterFiveFailuresUntilTheWindowEnds()
        {
            var now = DateTime.UtcNow; var r = new RateLimiter(5, TimeSpan.FromMinutes(1), () => now);
            for (int i = 0; i < 4; i++) { r.Fail("1.2.3.4"); Assert.Equal(0, r.RetryAfter("1.2.3.4")); }
            r.Fail("1.2.3.4"); Assert.True(r.RetryAfter("1.2.3.4") > 0);
            Assert.Equal(0, r.RetryAfter("5.6.7.8"));               // per client
            now = now.AddSeconds(61); Assert.Equal(0, r.RetryAfter("1.2.3.4"));
        }

        [Fact]
        public void ResetClears() { var r = new RateLimiter(2); r.Fail("a"); r.Fail("a"); Assert.True(r.RetryAfter("a") > 0); r.Reset("a"); Assert.Equal(0, r.RetryAfter("a")); }
    }

    public class CsrfTests
    {
        [Theory]
        [InlineData("GET", null, null, "h:8095", true)]
        [InlineData("GET", null, "http://evil.example", "h:8095", true)]            // reads are safe (SameSite cookie, JSON only)
        [InlineData("POST", null, null, "h:8095", false)]
        [InlineData("POST", "0", null, "h:8095", false)]
        [InlineData("POST", "1", null, "h:8095", true)]                              // non-browser client or same-origin without Origin
        [InlineData("POST", "1", "http://h:8095", "h:8095", true)]
        [InlineData("PUT", "1", "http://H:8095", "h:8095", true)]
        [InlineData("POST", "1", "http://evil.example", "h:8095", false)]
        [InlineData("POST", "1", "http://h:9999", "h:8095", false)]
        [InlineData("POST", "1", "null", "h:8095", false)]
        [InlineData("DELETE", "1", "https://home.example.com", "home.example.com", true)]
        [InlineData("DELETE", "1", "https://home.example.com:8443", "home.example.com:8443", true)]
        [InlineData("DELETE", "1", "https://other.example.com", "home.example.com", false)]
        public void Matrix(string method, string header, string origin, string host, bool ok) { Assert.Equal(ok, Csrf.Check(method, header, origin, host)); }
    }

    public class RedactorAndRingTests
    {
        [Fact]
        public void RedactsRegisteredSecrets()
        {
            Redactor.Register("SENTINEL-abc-123");
            Assert.Equal("auth <secret> ok", Redactor.Apply("auth SENTINEL-abc-123 ok"));
            Assert.Null(Redactor.Apply(null));
        }

        [Fact]
        public void RingKeepsTheLastLinesInOrder()
        {
            var r = new LogRing(10); for (int i = 0; i < 25; i++) r.Add("line " + i);
            var l = r.Last(3); Assert.Equal(new[] { "line 22", "line 23", "line 24" }, l);
            Assert.Equal(10, r.Last(1000).Count); Assert.Equal("line 15", r.Last(1000)[0]);
            Assert.Empty(new LogRing(10).Last(5));
        }
    }
}
