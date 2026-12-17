using System.Globalization;

namespace PlayerPlus.Core.Formats;

public static class TimeInput
{
    // "1:02:03", "1:23", "83" (seconds); a fraction only on the seconds, with a dot or a comma
    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3) return false;
        double total = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i].Trim();
            var last = i == parts.Length - 1;
            if (part.Length == 0 || part[0] is '+' or '-') return false;
            if (!last && !part.All(char.IsAsciiDigit)) return false;
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return false;
            // minutes and seconds after a colon stay under 60, the leading part may be any size
            if (i > 0 && value >= 60) return false;
            total = total * 60 + value;
        }
        seconds = total;
        return true;
    }
}
