using System;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace LicenseKit
{
    public sealed class VerifyResult
    {
        public bool Valid { get; private set; }
        public string Reason { get; private set; }
        public Payload Payload { get; private set; }

        private VerifyResult(bool valid, string reason, Payload payload)
        {
            Valid = valid; Reason = reason; Payload = payload;
        }

        internal static VerifyResult Ok(Payload p) { return new VerifyResult(true, null, p); }
        internal static VerifyResult Fail(string reason, Payload p = null)
        {
            return new VerifyResult(false, reason, p);
        }
    }

    /// <summary>Offline licence verification. See spec/LICENSE-FORMAT.md §6.</summary>
    public static class LicenseVerifier
    {
        internal static bool Ed25519Verify(byte[] publicKey, byte[] signature, byte[] message)
        {
            try
            {
                var signer = new Ed25519Signer();
                signer.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
                signer.BlockUpdate(message, 0, message.Length);
                return signer.VerifySignature(signature);
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static byte[] Concat(byte[] a, byte[] b)
        {
            var result = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, result, 0, a.Length);
            Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
            return result;
        }

        /// <summary>
        /// Eight ordered checks, stopping at the first failure. Pass
        /// <paramref name="email"/> as null to skip the binding check when
        /// re-verifying a key that was already accepted once.
        /// </summary>
        public static VerifyResult Verify(
            string key, byte[] publicKey, int productCode,
            string email = null, DateTime? today = null)
        {
            byte[] blob = Crockford.TryDecode(key);
            if (blob == null) return VerifyResult.Fail(Reasons.Malformed);

            int minimum = PayloadCodec.HeaderLen + PayloadCodec.SigLen + PayloadCodec.ChecksumLen;
            if (blob.Length < minimum) return VerifyResult.Fail(Reasons.Malformed);

            int rawLen = blob.Length - PayloadCodec.SigLen - PayloadCodec.ChecksumLen;
            var raw = new byte[rawLen];
            var signature = new byte[PayloadCodec.SigLen];
            var checksum = new byte[PayloadCodec.ChecksumLen];
            Buffer.BlockCopy(blob, 0, raw, 0, rawLen);
            Buffer.BlockCopy(blob, rawLen, signature, 0, PayloadCodec.SigLen);
            Buffer.BlockCopy(blob, rawLen + PayloadCodec.SigLen, checksum, 0, PayloadCodec.ChecksumLen);

            if (!PayloadCodec.FixedTimeEquals(checksum, PayloadCodec.Checksum(raw, signature)))
                return VerifyResult.Fail(Reasons.BadChecksum);

            string reason;
            Payload payload = PayloadCodec.Decode(raw, out reason);
            if (payload == null) return VerifyResult.Fail(reason);

            if (!Ed25519Verify(publicKey, signature, Concat(PayloadCodec.DomainLicense, raw)))
                return VerifyResult.Fail(Reasons.BadSignature, payload);

            if (payload.ProductCode != productCode)
                return VerifyResult.Fail(Reasons.WrongProduct, payload);

            if (email != null &&
                !PayloadCodec.FixedTimeEquals(payload.EmailTag, PayloadCodec.EmailTag(email)))
                return VerifyResult.Fail(Reasons.WrongEmail, payload);

            DateTime now = (today ?? DateTime.UtcNow).Date;
            if (payload.ExpiresOn.HasValue && now > payload.ExpiresOn.Value.Date)
                return VerifyResult.Fail(Reasons.Expired, payload);

            return VerifyResult.Ok(payload);
        }
    }
}
