using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host.Admin
{
    /// <summary>Salted PBKDF2-HMAC-SHA256 password records. The record is a small JSON object (alg, iterations, salt, hash); the password itself is never stored.</summary>
    public static class PasswordHasher
    {
        public const int Iterations = 210000, SaltBytes = 16, HashBytes = 32, MinLength = 8, MaxLength = 200;

        public static string Check(string password)
        {
            if (password == null || password.Length < MinLength) return "password must be at least " + MinLength + " characters";
            if (password.Length > MaxLength) return "password is too long (max " + MaxLength + ")";
            return null;
        }

        public static JObject Hash(string password, int iterations = Iterations)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var h = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
            return new JObject { ["v"] = 1, ["alg"] = "pbkdf2-sha256", ["iter"] = iterations, ["salt"] = Convert.ToBase64String(salt), ["hash"] = Convert.ToBase64String(h), ["updated"] = DateTime.UtcNow.ToString("o") };
        }

        public static bool Verify(string password, JObject rec)
        {
            try
            {
                if (password == null || rec == null || (string)rec["alg"] != "pbkdf2-sha256") return false;
                int iter = (int)rec["iter"]; if (iter < 1000) return false;
                var salt = Convert.FromBase64String((string)rec["salt"]); var want = Convert.FromBase64String((string)rec["hash"]);
                var got = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iter, HashAlgorithmName.SHA256, want.Length);
                return CryptographicOperations.FixedTimeEquals(got, want);
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>The one admin account, stored as &lt;data&gt;/secrets/admin.json. Missing file = no password yet (first run). Reset: delete the file and restart.</summary>
    public sealed class AdminAccount
    {
        private readonly string _path; private readonly object _lock = new object(); private readonly int _iterations;
        public AdminAccount(string path, int iterations = PasswordHasher.Iterations) { _path = path; _iterations = iterations; }

        public bool IsSet { get { lock (_lock) return Load() != null; } }

        private JObject Load() { try { return File.Exists(_path) ? JObject.Parse(File.ReadAllText(_path)) : null; } catch (Exception) { return null; } }

        /// <summary>First run only: fails when a password already exists.</summary>
        public string SetInitial(string password)
        {
            string e = PasswordHasher.Check(password); if (e != null) return e;
            lock (_lock)
            {
                if (File.Exists(_path)) return "an admin password is already set";
                try { SecureFile.WriteAtomic(_path, Encoding.UTF8.GetBytes(PasswordHasher.Hash(password, _iterations).ToString(Newtonsoft.Json.Formatting.Indented)), false, true); return null; }
                catch (Exception ex) { return "could not store the password: " + ex.Message; }
            }
        }

        public bool Verify(string password) { JObject r; lock (_lock) r = Load(); return r != null && PasswordHasher.Verify(password, r); }

        /// <summary>Null on success.</summary>
        public string Change(string current, string next)
        {
            string e = PasswordHasher.Check(next); if (e != null) return e;
            lock (_lock)
            {
                var r = Load(); if (r == null || !PasswordHasher.Verify(current, r)) return "current password is wrong";
                try { SecureFile.WriteAtomic(_path, Encoding.UTF8.GetBytes(PasswordHasher.Hash(next, _iterations).ToString(Newtonsoft.Json.Formatting.Indented)), false, true); return null; }
                catch (Exception ex) { return "could not store the password: " + ex.Message; }
            }
        }
    }

    /// <summary>In-memory sessions: 32 random bytes, 12 h idle expiry (each valid use renews it). Only a SHA-256 of the token is kept.</summary>
    public sealed class SessionStore
    {
        public static readonly TimeSpan DefaultIdle = TimeSpan.FromHours(12);
        private readonly Func<DateTime> _now; private readonly TimeSpan _idle; private readonly object _lock = new object();
        private readonly Dictionary<string, DateTime> _seen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        public const int MaxSessions = 20;

        public SessionStore(Func<DateTime> utcNow = null, TimeSpan? idle = null) { _now = utcNow ?? (() => DateTime.UtcNow); _idle = idle ?? DefaultIdle; }

        private static string Key(string token) { return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token))); }

        public string Create()
        {
            var token = Base64Url(RandomNumberGenerator.GetBytes(32)); var now = _now();
            lock (_lock)
            {
                Purge(now);
                while (_seen.Count >= MaxSessions) { var oldest = _seen.OrderBy(k => k.Value).First().Key; _seen.Remove(oldest); }
                _seen[Key(token)] = now;
            }
            return token;
        }

        public bool Validate(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 128) return false;
            var now = _now(); var k = Key(token);
            lock (_lock)
            {
                DateTime last; if (!_seen.TryGetValue(k, out last)) return false;
                if (now - last > _idle) { _seen.Remove(k); return false; }
                _seen[k] = now; return true;
            }
        }

        public void Revoke(string token) { if (string.IsNullOrEmpty(token)) return; lock (_lock) _seen.Remove(Key(token)); }
        public void RevokeAll() { lock (_lock) _seen.Clear(); }
        public int Count { get { lock (_lock) { Purge(_now()); return _seen.Count; } } }
        private void Purge(DateTime now) { foreach (var k in _seen.Where(x => now - x.Value > _idle).Select(x => x.Key).ToList()) _seen.Remove(k); }

        public static string Base64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    }

    /// <summary>Fixed-window failure counter per key (the client IP): after <c>Max</c> failures within <c>Window</c> the key is blocked until the window ends.</summary>
    public sealed class RateLimiter
    {
        private readonly int _max; private readonly TimeSpan _window; private readonly Func<DateTime> _now; private readonly object _lock = new object();
        private readonly Dictionary<string, KeyValuePair<DateTime, int>> _f = new Dictionary<string, KeyValuePair<DateTime, int>>(StringComparer.Ordinal);

        public RateLimiter(int max = 5, TimeSpan? window = null, Func<DateTime> utcNow = null) { _max = max; _window = window ?? TimeSpan.FromMinutes(1); _now = utcNow ?? (() => DateTime.UtcNow); }

        /// <summary>Seconds to wait when blocked, else 0.</summary>
        public int RetryAfter(string key)
        {
            var now = _now();
            lock (_lock)
            {
                KeyValuePair<DateTime, int> e; if (!_f.TryGetValue(key, out e)) return 0;
                if (now - e.Key >= _window) { _f.Remove(key); return 0; }
                return e.Value >= _max ? Math.Max(1, (int)Math.Ceiling((_window - (now - e.Key)).TotalSeconds)) : 0;
            }
        }

        public void Fail(string key)
        {
            var now = _now();
            lock (_lock)
            {
                if (_f.Count > 5000) foreach (var k in _f.Where(x => now - x.Value.Key >= _window).Select(x => x.Key).ToList()) _f.Remove(k);
                KeyValuePair<DateTime, int> e;
                if (_f.TryGetValue(key, out e) && now - e.Key < _window) _f[key] = new KeyValuePair<DateTime, int>(e.Key, e.Value + 1);
                else _f[key] = new KeyValuePair<DateTime, int>(now, 1);
            }
        }

        public void Reset(string key) { lock (_lock) _f.Remove(key); }
    }

    /// <summary>CSRF defence for the JSON API: every mutating call needs the custom header (a cross-site form or simple request cannot set it), and an Origin header, when sent, must be this host.</summary>
    public static class Csrf
    {
        public const string Header = "X-Floorboard-Admin";

        public static bool IsSafeMethod(string method) { return method == "GET" || method == "HEAD"; }

        /// <summary>True when <paramref name="origin"/> is an http(s) origin matching <paramref name="host"/> (host and port).</summary>
        public static bool SameOrigin(string origin, string host)
        {
            if (string.IsNullOrEmpty(origin) || string.IsNullOrEmpty(host)) return false;
            Uri o; if (!Uri.TryCreate(origin, UriKind.Absolute, out o) || (o.Scheme != "http" && o.Scheme != "https")) return false;
            Uri h; if (!Uri.TryCreate("http://" + host, UriKind.Absolute, out h)) return false;
            if (!string.Equals(o.Host, h.Host, StringComparison.OrdinalIgnoreCase)) return false;
            bool explicitPort = host.LastIndexOf(':') > host.LastIndexOf(']') && host.LastIndexOf(':') >= 0;
            return explicitPort ? o.Port == h.Port : (o.Port == 80 || o.Port == 443);
        }

        /// <summary>Normalise an http(s) origin to "scheme://host:port" (with default port omitted), or null when invalid.</summary>
        public static string NormalizeOrigin(string origin)
        {
            if (string.IsNullOrWhiteSpace(origin)) return null;
            Uri u; if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out u)) return null;
            if ((u.Scheme != "http" && u.Scheme != "https") || string.IsNullOrEmpty(u.Host)) return null;
            if (!string.IsNullOrEmpty(u.UserInfo) || !string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment)) return null;
            if (u.AbsolutePath != "/" && u.AbsolutePath != "") return null;
            bool defPort = (u.Scheme == "http" && u.Port == 80) || (u.Scheme == "https" && u.Port == 443);
            string host = u.HostNameType == UriHostNameType.IPv6 ? "[" + u.Host.Trim('[', ']') + "]" : u.Host.ToLowerInvariant();
            return defPort ? u.Scheme + "://" + host : u.Scheme + "://" + host + ":" + u.Port;
        }

        /// <summary>WebSocket Origin check: missing Origin is allowed (non-browser tools), otherwise it must match Host or an explicit entry in <paramref name="allowedOrigins"/>.</summary>
        public static bool CheckOrigin(string origin, string host, IEnumerable<string> allowedOrigins = null)
        {
            if (string.IsNullOrEmpty(origin)) return true;
            if (SameOrigin(origin, host)) return true;
            if (allowedOrigins == null) return false;
            string norm = NormalizeOrigin(origin);
            if (norm == null) return false;
            foreach (var a in allowedOrigins)
            {
                string an = NormalizeOrigin(a);
                if (an != null && string.Equals(norm, an, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <param name="host">the request's Host header</param>
        public static bool Check(string method, string headerValue, string origin, string host)
        {
            if (IsSafeMethod(method)) return true;
            if (headerValue != "1") return false;
            if (string.IsNullOrEmpty(origin)) return true;
            return SameOrigin(origin, host);
        }
    }

    /// <summary>File writes for settings and secrets: temp file then swap (never half a file), optional .bak of the previous file, owner-only permissions where the OS has them.</summary>
    public static class SecureFile
    {
        public static void WriteAtomic(string path, byte[] data, bool keepBak, bool secret)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)); Directory.CreateDirectory(dir);
            if (secret && !OperatingSystem.IsWindows()) { try { File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch (Exception) { } }
            string tmp = path + ".tmp", bak = path + ".bak";
            var opts = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
            if (secret && !OperatingSystem.IsWindows()) opts.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var fs = new FileStream(tmp, opts)) fs.Write(data, 0, data.Length);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, keepBak ? bak : null); }
            catch (Exception)
            {
                if (keepBak) File.Copy(path, bak, true);
                File.Delete(path); File.Move(tmp, path);
            }
        }
    }
}
