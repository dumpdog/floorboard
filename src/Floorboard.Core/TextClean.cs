using System.Globalization;
using System.Text;

namespace Floorboard.Core
{
    /// <summary>Display-name cleanup: drops invisible/format characters (soft hyphen, zero width, bidi marks, BOM) and control characters, then trims.</summary>
    public static class TextClean
    {
        public static string Name(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            StringBuilder sb = null;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool drop = c == '­' || (c >= '​' && c <= '‏') || (c >= '‪' && c <= '‮') || c == '⁠' || c == '﻿'
                    || char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;
                if (drop && sb == null) sb = new StringBuilder(s, 0, i, s.Length);
                if (!drop && sb != null) sb.Append(c);
            }
            return (sb == null ? s : sb.ToString()).Trim();
        }
    }
}
