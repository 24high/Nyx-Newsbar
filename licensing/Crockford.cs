using System;
using System.Collections.Generic;
using System.Text;

namespace LicenseKit
{
    /// <summary>Crockford Base32. See spec/LICENSE-FORMAT.md §4.2.</summary>
    public static class Crockford
    {
        private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        private static readonly Dictionary<char, int> Decode = BuildTable();
        private const string Separators = "-  \t\r\n";

        private static Dictionary<char, int> BuildTable()
        {
            var table = new Dictionary<char, int>();
            for (int i = 0; i < Alphabet.Length; i++)
            {
                table[Alphabet[i]] = i;
                table[char.ToLowerInvariant(Alphabet[i])] = i;
            }
            table['O'] = 0; table['o'] = 0;
            table['I'] = 1; table['i'] = 1;
            table['L'] = 1; table['l'] = 1;
            return table;
        }

        public static string Encode(byte[] data)
        {
            if (data == null || data.Length == 0) return string.Empty;
            var sb = new StringBuilder();
            int acc = 0, bits = 0;
            foreach (byte b in data)
            {
                acc = (acc << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    sb.Append(Alphabet[(acc >> bits) & 0x1F]);
                }
            }
            if (bits > 0) sb.Append(Alphabet[(acc << (5 - bits)) & 0x1F]);
            return sb.ToString();
        }

        /// <summary>Returns null when the string is not valid Crockford Base32.</summary>
        public static byte[] TryDecode(string text)
        {
            if (text == null) return null;
            var outBytes = new List<byte>(text.Length);
            int acc = 0, bits = 0;
            foreach (char ch in text)
            {
                if (Separators.IndexOf(ch) >= 0) continue;
                if (ch == 'U' || ch == 'u') return null;
                int val;
                if (!Decode.TryGetValue(ch, out val)) return null;
                acc = (acc << 5) | val;
                bits += 5;
                if (bits >= 8)
                {
                    bits -= 8;
                    outBytes.Add((byte)((acc >> bits) & 0xFF));
                }
            }
            return outBytes.ToArray();
        }

        public static string Group(string text, int size = 5)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder();
            for (int i = 0; i < text.Length; i += size)
            {
                if (i > 0) sb.Append('-');
                sb.Append(text.Substring(i, Math.Min(size, text.Length - i)));
            }
            return sb.ToString();
        }
    }
}
