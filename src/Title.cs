using System.Text;

namespace Jellyfin.Plugin.OriginalTitle;

public static class Title
{
    public static bool IsLatin(string text) =>
        text.EnumerateRunes().All(r => !Rune.IsLetter(r) || r.Value < 0x0300 || r.Value is >= 0x1E00 and <= 0x1EFF);
}
