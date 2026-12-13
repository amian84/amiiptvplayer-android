using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Infrastructure.Epg;

// Parses XMLTV documents into domain types. Channel ids are normalized the
// same way the playlist parser normalizes tvg-ids (trimmed, lower-case), so
// they match Channel.TvgId without further mapping.
// Gzip-compressed documents (".xml.gz", e.g. open-epg.com) are detected by
// their magic bytes (0x1F 0x8B) and decompressed before parsing, so callers
// do not need to know whether the URL serves plain XML or gzip.
public sealed class XmlTvParser : IXmlTvParser
{
    // Tope de la guía descomprimida (decisión OQ-5 de David): una
    // guía legítima ronda decenas de MB; más allá es una URL
    // equivocada o un gzip bomba y se rechaza sin aplicarla.
    public const long MaxDecompressedBytes = 200L * 1024 * 1024;

    private static readonly byte[] GzipMagicBytes = [0x1F, 0x8B];

    private readonly TimeProvider _timeProvider;
    private readonly long _maxDecompressedBytes;

    public XmlTvParser(TimeProvider timeProvider, long maxDecompressedBytes = MaxDecompressedBytes)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDecompressedBytes);
        _timeProvider = timeProvider;
        _maxDecompressedBytes = maxDecompressedBytes;
    }

    public EpgGuide Parse(Stream xmlStream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(xmlStream);
        cancellationToken.ThrowIfCancellationRequested();

        XDocument document;
        try
        {
            using Stream readableStream = new CappedReadStream(GetReadableStream(xmlStream), _maxDecompressedBytes);
            // El documento viene de un servidor no confiable: el DTD
            // se ignora y no se resuelve nada externo (sin expansión
            // de entidades ni XXE). No se prohíbe porque muchas guías
            // XMLTV reales traen un DOCTYPE inofensivo
            // (<!DOCTYPE tv SYSTEM "xmltv.dtd">) y deben cargar igual.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
            };
            using var reader = XmlReader.Create(readableStream, settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex) when (ex.InnerException is EpgGuideTooLargeException tooLarge)
        {
            throw tooLarge;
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

    // Detects gzip by its first two bytes and decompresses it; plain XML
    // passes through untouched. Non-seekable streams (e.g. an HTTP response
    // stream) are buffered into a MemoryStream first so the magic bytes can
    // be read without losing them.
    private Stream GetReadableStream(Stream xmlStream)
    {
        Stream bufferedStream = xmlStream;
        if (!xmlStream.CanSeek)
        {
            // Copia contando bytes: tampoco se bufferiza sin límite
            // un cuerpo que aún no sabemos si es gzip.
            var copy = new MemoryStream();
            using var capped = new CappedReadStream(xmlStream, _maxDecompressedBytes, leaveOpen: true);
            capped.CopyTo(copy);
            copy.Position = 0;
            bufferedStream = copy;
        }

        Span<byte> header = stackalloc byte[GzipMagicBytes.Length];
        int read = bufferedStream.Read(header);
        bufferedStream.Position = 0;
        if (read == GzipMagicBytes.Length && header.SequenceEqual(GzipMagicBytes))
        {
            return new GZipStream(bufferedStream, CompressionMode.Decompress, leaveOpen: false);
        }

        return bufferedStream;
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

    // DateTimeOffset solo admite offsets de ±14:00: uno mayor
    // (+1500, +1401) invalida ese programa, no la guía entera.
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
            || hours > 14
            || minutes > 59
            || (hours == 14 && minutes > 0))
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

    // Lectura con tope: cuenta los bytes que pasan y lanza
    // EpgGuideTooLargeException en cuanto se supera el máximo, sin
    // esperar a haberlo leído todo.
    private sealed class CappedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _maxBytes;
        private readonly bool _leaveOpen;
        private long _read;

        public CappedReadStream(Stream inner, long maxBytes, bool leaveOpen = false)
        {
            _inner = inner;
            _maxBytes = maxBytes;
            _leaveOpen = leaveOpen;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Count(_inner.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) =>
            Count(_inner.Read(buffer));

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default) =>
            Count(await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_leaveOpen)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Count(int read)
        {
            _read += read;
            if (_read > _maxBytes)
            {
                throw new EpgGuideTooLargeException(_maxBytes);
            }

            return read;
        }
    }
}
