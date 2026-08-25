using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace LicenseKit
{
    public enum LicenseState { Licensed, Trial, TrialExpired, Invalid }

    public sealed class LicenseStatus
    {
        public LicenseState State { get; internal set; }
        public int DaysLeft { get; internal set; }
        public string Reason { get; internal set; }
        public string LicenseeEmail { get; internal set; }

        /// <summary>Running on a cached token the server has not confirmed lately.</summary>
        public bool InGrace { get; internal set; }

        /// <summary>Whether the product may start. Honours <see cref="LicenseClient.DemoHardStop"/>.</summary>
        public bool MayRun
        {
            get
            {
                if (State == LicenseState.Licensed || State == LicenseState.Trial) return true;
                return !LicenseClient.DemoHardStop;
            }
        }
    }

    public sealed class ClientConfig
    {
        public string ProductId;
        public int ProductCode;

        /// <summary>32-byte Ed25519 key that signs licences. Kept offline by the vendor.</summary>
        public byte[] PublicKey;

        /// <summary>32-byte Ed25519 key that signs activation tokens. Lives on the server.</summary>
        public byte[] TokenPublicKey;

        public byte[] TrialSecret;
        public string ServiceUrl = "";
        public int TimeoutMs = 5000;
    }

    /// <summary>
    /// The public licensing API. Identical in shape across every client library.
    /// <para>
    /// Network failure never yields <see cref="LicenseState.Invalid"/>. An
    /// unreachable activation service means the cached token keeps the product
    /// running through its grace period; a customer must never see an outage on
    /// our side as an accusation of piracy.
    /// </para>
    /// </summary>
    public sealed class LicenseClient
    {
        public const int TokenValidityDays = 30;
        public const int GracePeriodDays = 14;

        /// <summary>Flip to false per product to let an expired trial keep running.</summary>
        public static bool DemoHardStop = true;

        private const int TokenBodyLen = 47;
        private const int ChallengeBodyLen = 51;

        private readonly ClientConfig _cfg;
        private readonly TrialStore _trial;

        /// <summary>The configuration this client was built with.</summary>
        public ClientConfig Config { get { return _cfg; } }

        public LicenseClient(ClientConfig config)
        {
            _cfg = config;
            _trial = new TrialStore(config.ProductId, config.TrialSecret);
        }

        // --- public API ---------------------------------------------------

        /// <summary>Resolve the current entitlement. Call early, before heavy init.</summary>
        public LicenseStatus Check()
        {
            string key = StoredKey();
            if (key != null)
            {
                VerifyResult result = LicenseVerifier.Verify(key, _cfg.PublicKey, _cfg.ProductCode);
                if (!result.Valid)
                    return new LicenseStatus { State = LicenseState.Invalid, Reason = result.Reason };

                string email = result.Payload.LicenseeEmail;

                // No activation service configured: the signature is the whole
                // story. Products shipped before the service exists land here.
                if (string.IsNullOrEmpty(_cfg.ServiceUrl))
                    return Licensed(email, false);

                string tokenState = TokenState();
                if (tokenState == "valid") { ClearUnconfirmed(); return Licensed(email, false); }
                if (tokenState == "grace") return Licensed(email, true);
                if (Revalidate()) { ClearUnconfirmed(); return Licensed(email, false); }

                // Service unreachable or no token yet. The key is
                // cryptographically valid, so the customer keeps working.
                if (UnconfirmedDays() <= GracePeriodDays) return Licensed(email, true);
                return new LicenseStatus
                {
                    State = LicenseState.Invalid, Reason = Reasons.ActivationExpired,
                };
            }

            TrialInfo info = _trial.Evaluate();
            if (info.Active)
                return new LicenseStatus { State = LicenseState.Trial, DaysLeft = info.DaysLeft };
            return new LicenseStatus
            {
                State = LicenseState.TrialExpired, Reason = info.ExpiredReason,
            };
        }

        /// <summary>Verify locally, then claim a slot and cache the token.</summary>
        public bool Activate(string key, string email)
        {
            VerifyResult result = LicenseVerifier.Verify(
                key, _cfg.PublicKey, _cfg.ProductCode, email);
            if (!result.Valid) return false;

            if (string.IsNullOrEmpty(_cfg.ServiceUrl)) { StoreKey(key); return true; }

            string body = Json.Write(new Dictionary<string, string>
            {
                { "key", key.Replace("-", "") },
                { "email", email },
                { "fingerprint", Fingerprint.Get() },
                { "product_code", _cfg.ProductCode.ToString(CultureInfo.InvariantCulture) },
            }).Replace("\"product_code\":\"" + _cfg.ProductCode + "\"",
                       "\"product_code\":" + _cfg.ProductCode);

            string response;
            bool reachable = Post("/activate", body, out response);
            if (!reachable)
            {
                // Cannot reach the service. Accept the licence locally; the
                // background revalidation claims the slot later.
                StoreKey(key);
                return true;
            }

            var parsed = Json.Read(response);
            string token = null;
            if (parsed != null) parsed.TryGetValue("token", out token);
            if (string.IsNullOrEmpty(token) || !VerifyToken(token, PayloadCodec.DomainToken))
                return false;

            StoreKey(key);
            Storage.WriteText(Storage.TokenPath(_cfg.ProductId), token);
            return true;
        }

        /// <summary>The string the user sends us when the machine has no network.</summary>
        public string OfflineChallenge(string key, string email)
        {
            VerifyResult result = LicenseVerifier.Verify(
                key, _cfg.PublicKey, _cfg.ProductCode, email);
            if (!result.Valid) throw new InvalidOperationException(result.Reason);

            byte[] fingerprint = FromHex(Fingerprint.Get());
            byte[] tag = PayloadCodec.EmailTag(email);
            var body = new byte[ChallengeBodyLen];
            body[0] = 1;
            body[1] = (byte)((_cfg.ProductCode >> 8) & 0xFF);
            body[2] = (byte)(_cfg.ProductCode & 0xFF);
            Buffer.BlockCopy(fingerprint, 0, body, 3, 32);
            Buffer.BlockCopy(tag, 0, body, 35, 8);
            ulong id = result.Payload.LicenseId;
            for (int i = 0; i < 8; i++) body[43 + i] = (byte)((id >> (56 - i * 8)) & 0xFF);

            byte[] crc;
            using (var sha = SHA256.Create())
                crc = sha.ComputeHash(LicenseVerifier.Concat(PayloadCodec.DomainChallenge, body));

            var full = new byte[ChallengeBodyLen + 2];
            Buffer.BlockCopy(body, 0, full, 0, ChallengeBodyLen);
            full[ChallengeBodyLen] = crc[0];
            full[ChallengeBodyLen + 1] = crc[1];

            StoreKey(key);
            return Crockford.Group(Crockford.Encode(full));
        }

        /// <summary>Accept the token the vendor mailed back for this machine.</summary>
        public bool OfflineActivate(string response)
        {
            if (!VerifyToken(response, PayloadCodec.DomainOffline)) return false;
            return Storage.WriteText(Storage.TokenPath(_cfg.ProductId), response);
        }

        public TrialInfo TrialInfo() { return _trial.Evaluate(); }

        /// <summary>Release the slot so the user can move machines themselves.</summary>
        public bool Deactivate()
        {
            if (string.IsNullOrEmpty(_cfg.ServiceUrl)) return false;
            string key = StoredKey();
            if (key == null) return false;

            string body = Json.Write(new Dictionary<string, string>
            {
                { "key", key.Replace("-", "") },
                { "fingerprint", Fingerprint.Get() },
            }).TrimEnd('}') + ",\"product_code\":" + _cfg.ProductCode + "}";

            string response;
            if (!Post("/deactivate", body, out response)) return false;
            Storage.Delete(Storage.TokenPath(_cfg.ProductId));
            Storage.Delete(Storage.LicensePath(_cfg.ProductId));
            return true;
        }

        // --- internals ------------------------------------------------------

        private static LicenseStatus Licensed(string email, bool grace)
        {
            return new LicenseStatus
            {
                State = LicenseState.Licensed, LicenseeEmail = email, InGrace = grace,
            };
        }

        private string StoredKey()
        {
            string raw = Storage.ReadText(Storage.LicensePath(_cfg.ProductId));
            if (string.IsNullOrEmpty(raw)) return null;
            raw = raw.Trim();
            if (!raw.StartsWith("{", StringComparison.Ordinal)) return raw;
            var envelope = Json.Read(raw);
            string key = null;
            if (envelope != null) envelope.TryGetValue("key", out key);
            return string.IsNullOrEmpty(key) ? null : key;
        }

        private void StoreKey(string key)
        {
            Storage.WriteText(Storage.LicensePath(_cfg.ProductId), key);
        }

        private bool VerifyToken(string token, byte[] domain)
        {
            byte[] blob = Crockford.TryDecode(token);
            if (blob == null || blob.Length != TokenBodyLen + 64) return false;

            var body = new byte[TokenBodyLen];
            var sig = new byte[64];
            Buffer.BlockCopy(blob, 0, body, 0, TokenBodyLen);
            Buffer.BlockCopy(blob, TokenBodyLen, sig, 0, 64);
            if (body[0] != 1) return false;

            // Activation tokens are signed by the server's token key, offline
            // responses by the vendor's licence key. Pick the right one.
            byte[] publicKey = domain == PayloadCodec.DomainToken
                ? (_cfg.TokenPublicKey ?? _cfg.PublicKey)
                : _cfg.PublicKey;

            if (!LicenseVerifier.Ed25519Verify(publicKey, sig,
                    LicenseVerifier.Concat(domain, body)))
                return false;
            if (PayloadCodec.ReadUInt16(body, 9) != _cfg.ProductCode) return false;

            var fp = new StringBuilder(64);
            for (int i = 15; i < 47; i++) fp.Append(body[i].ToString("x2"));
            return fp.ToString() == Fingerprint.Get();
        }

        private string TokenState()
        {
            string token = Storage.ReadText(Storage.TokenPath(_cfg.ProductId));
            if (string.IsNullOrEmpty(token)) return "lapsed";
            token = token.Trim();
            if (!VerifyToken(token, PayloadCodec.DomainToken) &&
                !VerifyToken(token, PayloadCodec.DomainOffline))
                return "lapsed";

            byte[] blob = Crockford.TryDecode(token);
            DateTime validUntil = PayloadCodec.Epoch.AddDays(PayloadCodec.ReadUInt16(blob, 13));
            DateTime today = DateTime.UtcNow.Date;
            if (today <= validUntil.Date) return "valid";
            if (today <= validUntil.Date.AddDays(GracePeriodDays)) return "grace";
            return "lapsed";
        }

        private bool Revalidate()
        {
            string key = StoredKey();
            if (key == null || string.IsNullOrEmpty(_cfg.ServiceUrl)) return false;
            string body = "{\"key\":\"" + key.Replace("-", "") + "\",\"fingerprint\":\"" +
                          Fingerprint.Get() + "\",\"product_code\":" + _cfg.ProductCode + "}";
            string response;
            if (!Post("/revalidate", body, out response)) return false;
            var parsed = Json.Read(response);
            string token = null;
            if (parsed != null) parsed.TryGetValue("token", out token);
            if (string.IsNullOrEmpty(token) || !VerifyToken(token, PayloadCodec.DomainToken))
                return false;
            return Storage.WriteText(Storage.TokenPath(_cfg.ProductId), token);
        }

        private int UnconfirmedDays()
        {
            string path = Storage.UnconfirmedPath(_cfg.ProductId);
            string raw = Storage.ReadText(path);
            DateTime today = DateTime.UtcNow.Date;
            DateTime started;
            if (!string.IsNullOrEmpty(raw) &&
                DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out started))
            {
                int days = (int)(today - started.Date).TotalDays;
                return days < 0 ? 0 : days;
            }
            Storage.WriteText(path, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return 0;
        }

        private void ClearUnconfirmed()
        {
            Storage.Delete(Storage.UnconfirmedPath(_cfg.ProductId));
        }

        /// <summary>Returns false when the service could not be reached at all.</summary>
        /// <remarks>
        /// HttpWebRequest is obsolete on modern .NET but is the one HTTP client
        /// that behaves identically on net472 and net8 with a per-request
        /// timeout and no extra package. Twelve C# products share this file;
        /// a warning here would surface in every one of their builds.
        /// </remarks>
#pragma warning disable SYSLIB0014
        private bool Post(string path, string jsonBody, out string response)
        {
            response = null;
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(
                    _cfg.ServiceUrl.TrimEnd('/') + path);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.Timeout = _cfg.TimeoutMs;
                request.ReadWriteTimeout = _cfg.TimeoutMs;

                byte[] payload = Encoding.UTF8.GetBytes(jsonBody);
                request.ContentLength = payload.Length;
                using (Stream stream = request.GetRequestStream())
                    stream.Write(payload, 0, payload.Length);

                using (var resp = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    response = reader.ReadToEnd();
                    return true;
                }
            }
            catch (WebException ex)
            {
                // A 4xx is a real answer from the service, not a network failure.
                if (ex.Response != null)
                {
                    try
                    {
                        using (var reader = new StreamReader(
                            ex.Response.GetResponseStream(), Encoding.UTF8))
                        {
                            response = reader.ReadToEnd();
                            return true;
                        }
                    }
                    catch (Exception) { return false; }
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }
#pragma warning restore SYSLIB0014

        private static byte[] FromHex(string hex)
        {
            var result = new byte[hex.Length / 2];
            for (int i = 0; i < result.Length; i++)
                result[i] = byte.Parse(hex.Substring(i * 2, 2),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return result;
        }
    }
}
