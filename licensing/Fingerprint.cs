using System;
using System.Security.Cryptography;
using System.Text;

namespace LicenseKit
{
    /// <summary>
    /// Machine fingerprint. Only the SHA-256 hash ever leaves the machine;
    /// raw hardware identifiers are never transmitted or stored.
    /// </summary>
    public static class Fingerprint
    {
        private static string _cached;

        public static string Get()
        {
            if (_cached != null) return _cached;
            string signals = string.Join("|", new[]
            {
                SafeGet(() => Environment.OSVersion.Platform.ToString()),
                SafeGet(() => Environment.MachineName),
                SafeGet(() => Environment.ProcessorCount.ToString()),
                SafeGet(() => Environment.Is64BitOperatingSystem ? "x64" : "x86"),
                SafeGet(() => Environment.GetFolderPath(Environment.SpecialFolder.System)),
            });
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(signals));
                var sb = new StringBuilder(64);
                foreach (byte b in digest) sb.Append(b.ToString("x2"));
                _cached = sb.ToString();
                return _cached;
            }
        }

        private static string SafeGet(Func<string> getter)
        {
            try { return getter() ?? string.Empty; }
            catch (Exception) { return string.Empty; }
        }
    }
}
