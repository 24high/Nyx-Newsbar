using System;
using System.Security.Cryptography;
using System.Text;

namespace LicenseKit
{
    /// <summary>A decoded LK1 payload. See spec/LICENSE-FORMAT.md §2.</summary>
    public sealed class Payload
    {
        public int ProductCode { get; internal set; }
        public ulong LicenseId { get; internal set; }
        public DateTime IssuedOn { get; internal set; }
        public int Slots { get; internal set; }
        public byte[] EmailTag { get; internal set; }
        public int Edition { get; internal set; }
        public DateTime? ExpiresOn { get; internal set; }
        public string LicenseeEmail { get; internal set; }
        public string LicenseeName { get; internal set; }
    }

    internal static class PayloadCodec
    {
        internal const int FormatVersion = 1;
        internal const int HeaderLen = 24;
        internal const int SigLen = 64;
        internal const int ChecksumLen = 2;
        internal const int EmailTagLen = 8;
        internal const int Perpetual = 0xFFFF;

        internal static readonly DateTime Epoch = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        internal static readonly byte[] DomainLicense = Encoding.ASCII.GetBytes("LK1-license-v1");
        internal static readonly byte[] DomainToken = Encoding.ASCII.GetBytes("LK1-token-v1");
        internal static readonly byte[] DomainOffline = Encoding.ASCII.GetBytes("LK1-offline-v1");
        internal static readonly byte[] DomainChallenge = Encoding.ASCII.GetBytes("LK1-challenge");
        internal static readonly byte[] DomainChecksum = Encoding.ASCII.GetBytes("LK1-checksum");
        internal static readonly byte[] DomainEmail = Encoding.ASCII.GetBytes("LK1|email|");

        private const byte BitExpiry = 0x01, BitEmail = 0x02, BitName = 0x04, BitsReserved = 0xF8;

        internal static ushort ReadUInt16(byte[] b, int offset)
        {
            return (ushort)((b[offset] << 8) | b[offset + 1]);
        }

        internal static ulong ReadUInt64(byte[] b, int offset)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | b[offset + i];
            return v;
        }

        /// <summary>ASCII-only lowercasing, deliberately not culture-aware.</summary>
        internal static byte[] NormalizeEmail(string email)
        {
            string trimmed = (email ?? string.Empty).Trim();
            var sb = new StringBuilder(trimmed.Length);
            foreach (char c in trimmed)
                sb.Append(c >= 'A' && c <= 'Z' ? (char)(c + 32) : c);
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        internal static byte[] EmailTag(string email)
        {
            byte[] normalized = NormalizeEmail(email);
            var buffer = new byte[DomainEmail.Length + normalized.Length];
            Buffer.BlockCopy(DomainEmail, 0, buffer, 0, DomainEmail.Length);
            Buffer.BlockCopy(normalized, 0, buffer, DomainEmail.Length, normalized.Length);
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(buffer);
                var tag = new byte[EmailTagLen];
                Buffer.BlockCopy(digest, 0, tag, 0, EmailTagLen);
                return tag;
            }
        }

        internal static byte[] Checksum(byte[] payload, byte[] signature)
        {
            var buffer = new byte[DomainChecksum.Length + payload.Length + signature.Length];
            int p = 0;
            Buffer.BlockCopy(DomainChecksum, 0, buffer, p, DomainChecksum.Length); p += DomainChecksum.Length;
            Buffer.BlockCopy(payload, 0, buffer, p, payload.Length); p += payload.Length;
            Buffer.BlockCopy(signature, 0, buffer, p, signature.Length);
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(buffer);
                return new[] { digest[0], digest[1] };
            }
        }

        /// <summary>Constant-time comparison. Never use SequenceEqual on a tag.</summary>
        internal static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        /// <summary>Parses a payload. Returns null and sets <paramref name="reason"/> on failure.</summary>
        internal static Payload Decode(byte[] data, out string reason)
        {
            reason = null;
            if (data.Length < HeaderLen) { reason = Reasons.Malformed; return null; }
            if (data[0] != FormatVersion) { reason = Reasons.UnsupportedVersion; return null; }
            byte fields = data[1];
            if ((fields & BitsReserved) != 0) { reason = Reasons.Malformed; return null; }

            var p = new Payload
            {
                Edition = data[2],
                ProductCode = ReadUInt16(data, 3),
                LicenseId = ReadUInt64(data, 5),
                IssuedOn = Epoch.AddDays(ReadUInt16(data, 13)),
                Slots = data[15],
                EmailTag = new byte[EmailTagLen],
            };
            Buffer.BlockCopy(data, 16, p.EmailTag, 0, EmailTagLen);

            int pos = HeaderLen;
            if ((fields & BitExpiry) != 0)
            {
                if (data.Length < pos + 2) { reason = Reasons.Malformed; return null; }
                int raw = ReadUInt16(data, pos);
                pos += 2;
                if (raw != Perpetual) p.ExpiresOn = Epoch.AddDays(raw);
            }
            if ((fields & BitEmail) != 0)
            {
                p.LicenseeEmail = ReadString(data, ref pos, out reason);
                if (reason != null) return null;
            }
            if ((fields & BitName) != 0)
            {
                p.LicenseeName = ReadString(data, ref pos, out reason);
                if (reason != null) return null;
            }
            if (pos != data.Length) { reason = Reasons.Malformed; return null; }
            return p;
        }

        private static string ReadString(byte[] data, ref int pos, out string reason)
        {
            reason = null;
            if (data.Length < pos + 1) { reason = Reasons.Malformed; return null; }
            int len = data[pos];
            pos += 1;
            if (len == 0 || data.Length < pos + len) { reason = Reasons.Malformed; return null; }
            string value = Encoding.UTF8.GetString(data, pos, len);
            pos += len;
            return value;
        }
    }

    /// <summary>Machine-readable failure reasons, identical across all clients.</summary>
    public static class Reasons
    {
        public const string Malformed = "malformed";
        public const string BadChecksum = "bad_checksum";
        public const string UnsupportedVersion = "unsupported_version";
        public const string BadSignature = "bad_signature";
        public const string WrongProduct = "wrong_product";
        public const string WrongEmail = "wrong_email";
        public const string Expired = "expired";
        public const string ActivationExpired = "activation_expired";
    }
}
