using System;
using System.IO;
using System.Linq;
using System.Text;
using Floorboard.Core;
using Newtonsoft.Json.Linq;

namespace Floorboard.Host.Admin
{
    /// <summary>
    /// Optional host-level action PIN for risky panel commands (door unlock, garage/gate open).
    /// Stored as a salted PBKDF2-HMAC-SHA256 record in &lt;data&gt;/secrets/action-pin.
    /// Enforces both per-client and host-wide rate limits so reconnecting cannot bypass lockouts.
    /// </summary>
    public sealed class ActionPin : IActionPinVerifier
    {
        public const int MinLength = 4, MaxLength = 32;
        public const int MaxClientFailures = 5, MaxGlobalFailures = 15;
        public static readonly TimeSpan LockoutWindow = TimeSpan.FromMinutes(5);

        private readonly string _path;
        private readonly int _iterations;
        private readonly RateLimiter _perClient;
        private readonly RateLimiter _global;
        private readonly object _lock = new object();

        public ActionPin(string path, int iterations = PasswordHasher.Iterations, Func<DateTime> utcNow = null)
        {
            _path = path;
            _iterations = iterations;
            _perClient = new RateLimiter(MaxClientFailures, LockoutWindow, utcNow);
            _global = new RateLimiter(MaxGlobalFailures, LockoutWindow, utcNow);
        }

        public string FilePath { get { return _path; } }

        public bool IsSet { get { lock (_lock) return Load() != null; } }
        public bool IsRequired { get { return IsSet; } }

        public string UpdatedUtc
        {
            get
            {
                lock (_lock)
                {
                    try { return !string.IsNullOrEmpty(_path) && File.Exists(_path) ? File.GetLastWriteTimeUtc(_path).ToString("o") : null; }
                    catch (Exception) { return null; }
                }
            }
        }

        private JObject Load()
        {
            try { return !string.IsNullOrEmpty(_path) && File.Exists(_path) ? JObject.Parse(File.ReadAllText(_path)) : null; }
            catch (Exception) { return null; }
        }

        public static string ValidateFormat(string pin)
        {
            if (string.IsNullOrEmpty(pin) || pin.Length < MinLength) return "PIN must be at least " + MinLength + " characters";
            if (pin.Length > MaxLength) return "PIN is too long (max " + MaxLength + ")";
            if (pin.Any(char.IsControl)) return "PIN cannot contain control characters";
            return null;
        }

        /// <summary>Set or replace the action PIN. Returns null on success, else a user-safe error.</summary>
        public string Set(string pin)
        {
            string err = ValidateFormat(pin); if (err != null) return err;
            if (string.IsNullOrEmpty(_path)) return "no action PIN file is configured";
            lock (_lock)
            {
                try
                {
                    var rec = PasswordHasher.Hash(pin, _iterations);
                    SecureFile.WriteAtomic(_path, new UTF8Encoding(false).GetBytes(rec.ToString(Newtonsoft.Json.Formatting.Indented) + "\n"), false, true);
                    Redactor.Register(pin);
                    return null;
                }
                catch (Exception ex) { return "could not store the PIN: " + Redactor.Apply(ex.Message); }
            }
        }

        /// <summary>Remove the action PIN so risky actions no longer require one.</summary>
        public string Clear()
        {
            lock (_lock)
            {
                try { if (!string.IsNullOrEmpty(_path) && File.Exists(_path)) File.Delete(_path); return null; }
                catch (Exception ex) { return "could not remove the PIN: " + Redactor.Apply(ex.Message); }
            }
        }

        public string Verify(string clientKey, string pin)
        {
            JObject rec;
            lock (_lock) rec = Load();
            if (rec == null) return null;

            string ck = string.IsNullOrWhiteSpace(clientKey) ? "unknown" : clientKey.Trim();
            int wait = Math.Max(_perClient.RetryAfter(ck), _global.RetryAfter("*"));
            if (wait > 0) return "too many wrong PIN attempts: try again in " + wait + " s";
            if (string.IsNullOrEmpty(pin)) return "PIN required";

            if (PasswordHasher.Verify(pin, rec))
            {
                _perClient.Reset(ck);
                return null;
            }
            _perClient.Fail(ck);
            _global.Fail("*");
            wait = Math.Max(_perClient.RetryAfter(ck), _global.RetryAfter("*"));
            return wait > 0 ? "too many wrong PIN attempts: try again in " + wait + " s" : "wrong PIN";
        }
    }
}
