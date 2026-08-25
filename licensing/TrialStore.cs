using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LicenseKit
{
    public sealed class TrialInfo
    {
        public bool Active { get; internal set; }
        public int DaysLeft { get; internal set; }
        public DateTime? FirstRun { get; internal set; }
        public string ExpiredReason { get; internal set; }
    }

    /// <summary>
    /// Seven-day trial with a tamper-evident record. See spec §9.
    /// <para>
    /// The HMAC secret ships inside the binary. Anyone willing to disassemble
    /// the program can forge a record. This defeats deleting a folder and
    /// winding the clock back, nothing more. It is not DRM.
    /// </para>
    /// </summary>
    public sealed class TrialStore
    {
        public const int TrialDays = 7;
        private static readonly byte[] DomainTrial = Encoding.ASCII.GetBytes("LK1-trial-v1");

        private readonly string _productId;
        private readonly byte[] _secret;

        public TrialStore(string productId, byte[] secret)
        {
            _productId = productId;
            _secret = secret;
        }

        public TrialInfo Evaluate()
        {
            var primary = Load(Storage.ReadText(Storage.TrialPath(_productId)));
            string shadowRaw = Storage.ReadText(Storage.TrialShadowPath(_productId));
#if NET472
            if (shadowRaw == null) shadowRaw = RegistryShadow.Read(_productId);
#endif
            var shadow = Load(shadowRaw);

            if (IsTampered(primary) || IsTampered(shadow))
                return new TrialInfo { Active = false, DaysLeft = 0, ExpiredReason = "tampered" };

            DateTime now = DateTime.UtcNow;
            string fp = Fingerprint.Get();

            var records = new List<Dictionary<string, string>>();
            if (primary != null) records.Add(primary);
            if (shadow != null) records.Add(shadow);

            if (records.Count == 0)
            {
                Write(now, now, fp);
                return new TrialInfo { Active = true, DaysLeft = TrialDays, FirstRun = now };
            }

            DateTime? earliest = null, latest = null;
            foreach (var r in records)
            {
                DateTime first, last;
                if (TryParse(r, "first_run", out first) && (!earliest.HasValue || first < earliest.Value))
                    earliest = first;
                if (TryParse(r, "last_seen", out last) && (!latest.HasValue || last > latest.Value))
                    latest = last;
            }
            if (!earliest.HasValue)
                return new TrialInfo { Active = false, DaysLeft = 0, ExpiredReason = "tampered" };

            DateTime firstRun = earliest.Value;
            DateTime lastSeen = latest ?? firstRun;

            // Clock rollback: the machine claims it is earlier than we last ran.
            if (now < lastSeen.AddMinutes(-5))
                return new TrialInfo
                {
                    Active = false, DaysLeft = 0, FirstRun = firstRun,
                    ExpiredReason = "clock_rollback",
                };

            Write(firstRun, now > lastSeen ? now : lastSeen, fp);

            TimeSpan elapsed = now - firstRun;
            if (elapsed.TotalDays >= TrialDays)
                return new TrialInfo
                {
                    Active = false, DaysLeft = 0, FirstRun = firstRun,
                    ExpiredReason = "elapsed",
                };

            int left = TrialDays - (int)elapsed.TotalDays;
            return new TrialInfo
            {
                Active = true, DaysLeft = left < 1 ? 1 : left, FirstRun = firstRun,
            };
        }

        private static bool IsTampered(Dictionary<string, string> record)
        {
            return record != null && record.ContainsKey("_tampered");
        }

        private static bool TryParse(Dictionary<string, string> record, string field, out DateTime value)
        {
            value = default(DateTime);
            string raw;
            if (record == null || !record.TryGetValue(field, out raw) || raw == null) return false;
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out value);
        }

        private Dictionary<string, string> Load(string text)
        {
            var record = Json.Read(text);
            if (record == null) return null;
            string firstRun, lastSeen, fingerprint, mac;
            if (!record.TryGetValue("first_run", out firstRun) ||
                !record.TryGetValue("last_seen", out lastSeen) ||
                !record.TryGetValue("fingerprint", out fingerprint) ||
                !record.TryGetValue("mac", out mac) ||
                firstRun == null || lastSeen == null || fingerprint == null || mac == null)
                return null;

            string expected = Mac(firstRun, lastSeen, fingerprint);
            // A record that fails its MAC counts as expired, never as absent:
            // otherwise corrupting the file would grant a fresh trial.
            if (!PayloadCodec.FixedTimeEquals(FromHex(expected), FromHex(mac)))
                return new Dictionary<string, string> { { "_tampered", "1" } };
            return record;
        }

        private void Write(DateTime firstRun, DateTime lastSeen, string fingerprint)
        {
            string first = Iso(firstRun), last = Iso(lastSeen);
            var record = new Dictionary<string, string>
            {
                { "v", "1" },
                { "product", _productId },
                { "first_run", first },
                { "last_seen", last },
                { "fingerprint", fingerprint },
                { "mac", Mac(first, last, fingerprint) },
            };
            string blob = Json.Write(record);
            Storage.WriteText(Storage.TrialPath(_productId), blob);
            Storage.WriteText(Storage.TrialShadowPath(_productId), blob);
#if NET472
            RegistryShadow.Write(_productId, blob);
#endif
        }

        private static string Iso(DateTime value)
        {
            return value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture);
        }

        private string Mac(string firstRun, string lastSeen, string fingerprint)
        {
            var parts = new List<byte[]>
            {
                DomainTrial,
                Encoding.UTF8.GetBytes(_productId),
                Encoding.UTF8.GetBytes(firstRun),
                Encoding.UTF8.GetBytes(lastSeen),
                Encoding.UTF8.GetBytes(fingerprint),
            };
            var pipe = new byte[] { (byte)'|' };
            var buffer = new List<byte>();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) buffer.AddRange(pipe);
                buffer.AddRange(parts[i]);
            }
            using (var hmac = new HMACSHA256(_secret))
            {
                byte[] digest = hmac.ComputeHash(buffer.ToArray());
                var sb = new StringBuilder(64);
                foreach (byte b in digest) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static byte[] FromHex(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return new byte[0];
            var result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out result[i]))
                    return new byte[0];
            }
            return result;
        }
    }
}
