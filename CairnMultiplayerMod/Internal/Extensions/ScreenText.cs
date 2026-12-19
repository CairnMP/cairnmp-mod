using System;
using System.Globalization;
using System.Text;

namespace CairnMultiplayerMod.Internal.Extensions;

/// <summary>Fits a mod's text to one line of CairnMP's chat or HUD.</summary>
internal static class ScreenText
{
    /// <summary>
    /// Control characters, line breaks included, become spaces, and invisible format
    /// characters go. The text stops at <paramref name="maxLength"/> characters. Empty when
    /// nothing is left.
    /// </summary>
    internal static string ToLine(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var line = new StringBuilder(Math.Min(text.Length, maxLength));
        for (int i = 0; i < text.Length; i++)
        {
            // A character outside the basic plane takes two chars: keep both halves or neither.
            int width = char.IsSurrogatePair(text, i) ? 2 : 1;
            char c = text[i];
            bool visible = !(width == 1 && char.IsSurrogate(c))
                           && CharUnicodeInfo.GetUnicodeCategory(text, i) != UnicodeCategory.Format;
            if (visible)
            {
                if (line.Length + width > maxLength) break;
                if (char.IsControl(c)) line.Append(' ');
                else line.Append(text, i, width);
            }
            i += width - 1;
        }
        return line.ToString().Trim();
    }
}
