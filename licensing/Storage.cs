using System;
using System.IO;

namespace LicenseKit
{
    /// <summary>
    /// Where a product keeps its licence and trial state. Two locations are
    /// used for the trial record so deleting the app's folder does not hand
    /// out a fresh trial.
    /// </summary>
    public static class Storage
    {
        public static string ConfigDir(string productId)
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(root))
                root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            string dir = Path.Combine(root, productId);
            TryCreate(dir);
            return dir;
        }

        /// <summary>
        /// The redundant trial location. On Windows this is the registry, which
        /// survives a user clearing out %APPDATA%.
        /// </summary>
        public static string ShadowDir(string productId)
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(root))
                root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
            string dir = Path.Combine(root, "Microsoft", "Windows", "Caches");
            TryCreate(dir);
            return dir;
        }

        public static string LicensePath(string productId)
        {
            return Path.Combine(ConfigDir(productId), productId + ".lic");
        }

        public static string TokenPath(string productId)
        {
            return Path.Combine(ConfigDir(productId), "activation.token");
        }

        public static string TrialPath(string productId)
        {
            return Path.Combine(ConfigDir(productId), "trial.json");
        }

        public static string TrialShadowPath(string productId)
        {
            return Path.Combine(ShadowDir(productId), "." + productId + ".state");
        }

        public static string UnconfirmedPath(string productId)
        {
            return Path.Combine(ConfigDir(productId), "unconfirmed.since");
        }

        public static string ReadText(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (Exception) { return null; }
        }

        public static bool WriteText(string path, string content)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) TryCreate(dir);
                File.WriteAllText(path, content);
                return true;
            }
            catch (Exception) { return false; }
        }

        public static void Delete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception) { /* best effort */ }
        }

        private static void TryCreate(string dir)
        {
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch (Exception) { /* caller degrades gracefully */ }
        }
    }

#if NET472
    /// <summary>Registry-backed shadow copy, Windows only.</summary>
    internal static class RegistryShadow
    {
        private const string KeyPath = @"Software\Classes\CLSID\{0}\Shell";

        internal static string Read(string productId)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    string.Format(KeyPath, productId)))
                {
                    return key == null ? null : key.GetValue("State") as string;
                }
            }
            catch (Exception) { return null; }
        }

        internal static void Write(string productId, string value)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    string.Format(KeyPath, productId)))
                {
                    if (key != null) key.SetValue("State", value);
                }
            }
            catch (Exception) { /* best effort */ }
        }
    }
#endif
}
