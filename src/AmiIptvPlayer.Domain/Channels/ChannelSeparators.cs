namespace AmiIptvPlayer.Domain.Channels;

// Detector de canales separadores de una lista M3U: ristras de "#" o
// "=" como "#1 ########## Spain" o "=========== LATAM General".
// Un solo "#" no basta: "#0 ES" y "#Vamos ES" son canales reales.
public static class ChannelSeparators
{
    private const int MinSeparatorRunLength = 3;

    public static bool IsSeparator(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        int runLength = 0;
        foreach (char character in title)
        {
            if (character is '#' or '=')
            {
                runLength++;
                if (runLength >= MinSeparatorRunLength)
                {
                    return true;
                }
            }
            else
            {
                runLength = 0;
            }
        }

        return false;
    }
}
