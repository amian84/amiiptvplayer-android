using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Epg;

// Parses XMLTV documents into domain types. Channel ids are normalized the
// same way the playlist parser normalizes tvg-ids (trimmed, lower-case), so
// they match Channel.TvgId without further mapping.
public sealed class XmlTvParser : IXmlTvParser
{
    private readonly TimeProvider _timeProvider;

    public XmlTvParser(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    public EpgGuide Parse(Stream xmlStream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(xmlStream);
        cancellationToken.ThrowIfCancellationRequested();

        XDocument document;
        try
        {
            document = XDocument.Load(xmlStream);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"The EPG data is not a well-formed XML document: {ex.Message}", ex);
        }

        if (document.Root is null || !string.Equals(document.Root.Name.LocalName, "tv", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The EPG document has no <tv> root element.");
        }

        var programmes = new List<EpgProgramme>();
        foreach (XElement element in document.Root.Elements())
        {
            if (!string.Equals(element.Name.LocalName, "programme", StringComparison.Ordinal))
            {
                continue;
            }

            EpgProgramme? programme = ParseProgramme(element);
            if (programme is not null)
            {
                programmes.Add(programme);
            }
        }

        var byChannel = programmes
            .GroupBy(programme => programme.ChannelId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<EpgProgramme>)group.OrderBy(programme => programme.Start).ToList());

        return new EpgGuide(byChannel, _timeProvider.GetUtcNow());
    }

    private static EpgProgramme? ParseProgramme(XElement element)
    {
        string channelId = NormalizeChannelId(element.Attribute("channel")?.Value);
        if (string.IsNullOrWhiteSpace(channelId))
        {
            return null;
        }

        string? title = ChildText(element, "title");
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        DateTimeOffset? start = TryParseXmlTvDate(element.Attribute("start")?.Value);
        DateTimeOffset? stop = TryParseXmlTvDate(element.Attribute("stop")?.Value);
        if (start is null || stop is null)
        {
            return null;
        }

        return new EpgProgramme(
            channelId,
            title,
            start.Value,
            stop.Value,
            ChildText(element, "desc"),
            ChildText(element, "category"),
            element.Elements().FirstOrDefault(child => string.Equals(child.Name.LocalName, "icon", StringComparison.Ordinal))?.Attribute("src")?.Value);
    }

    private static string NormalizeChannelId(string? channelId) =>
        string.IsNullOrWhiteSpace(channelId) ? string.Empty : channelId.Trim().ToLowerInvariant();

    private static string? ChildText(XElement element, string localName)
    {
        string? text = element.Elements()
            .FirstOrDefault(child => string.Equals(child.Name.LocalName, localName, StringComparison.Ordinal))
            ?.Value.Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    // XMLTV dates look like "20261209193000 +0100", "20261209200000Z" or
    // "20261209200000" (no offset means UTC).
    private static DateTimeOffset? TryParseXmlTvDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim();
        if (text.Length < 14)
        {
            return null;
        }

        if (!DateTime.TryParseExact(
                text[..14],
                "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTime dateTime))
        {
            return null;
        }

        string offsetText = text[14..].Trim();
        if (offsetText.Length == 0 || string.Equals(offsetText, "Z", StringComparison.OrdinalIgnoreCase))
        {
            return new DateTimeOffset(dateTime, TimeSpan.Zero);
        }

        if (!TryParseOffset(offsetText, out TimeSpan offset))
        {
            return null;
        }

        return new DateTimeOffset(dateTime, offset);
    }

    private static bool TryParseOffset(string offsetText, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (offsetText.Length < 5)
        {
            return false;
        }

        char sign = offsetText[0];
        if (sign is not '+' and not '-')
        {
            return false;
        }

        string digits = offsetText[1..].Replace(":", string.Empty, StringComparison.Ordinal);
        if (digits.Length != 4
            || !int.TryParse(digits[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int hours)
            || !int.TryParse(digits[2..], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
            || hours > 23
            || minutes > 59)
        {
            return false;
        }

        offset = new TimeSpan(hours, minutes, 0);
        if (sign == '-')
        {
            offset = -offset;
        }

        return true;
    }
}
