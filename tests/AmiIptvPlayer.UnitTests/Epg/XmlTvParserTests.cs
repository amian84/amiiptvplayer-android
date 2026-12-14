using System.IO.Compression;
using System.Text;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Epg;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

public sealed class XmlTvParserTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    private const string SampleXmlTv = """
        <?xml version="1.0" encoding="UTF-8"?>
        <tv>
          <channel id="News.One"><display-name>News One</display-name></channel>
          <channel id="Sport.One"><display-name>Sport One</display-name></channel>
          <channel id="Empty.One"><display-name>Empty</display-name></channel>
          <programme start="20261209193000 +0100" stop="20261209200000 +0100" channel="News.One">
            <title>Evening News</title>
            <desc>Daily news roundup.</desc>
            <category>News</category>
            <icon src="https://example.test/news.png" />
          </programme>
          <programme start="20261209200000 +0100" stop="20261209203000 +0100" channel="News.One">
            <title>Weather</title>
          </programme>
          <programme start="20261209180000Z" stop="20261209190000Z" channel="Sport.One">
            <title>Match of the Day</title>
          </programme>
          <programme start="20261209180000" stop="20261209190000" channel="Sport.One">
            <title>Highlights</title>
          </programme>
          <programme start="bad-date" stop="20261209190000Z" channel="Sport.One">
            <title>Skipped</title>
          </programme>
          <programme start="20261209180000Z" stop="20261209190000Z">
            <title>No Channel</title>
          </programme>
        </tv>
        """;

    [Fact]
    public void Should_ParseProgrammes_When_XmlIsValidXmlTv()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, SampleXmlTv);

        guide.HasChannel("news.one").Should().BeTrue();
        guide.HasChannel("sport.one").Should().BeTrue();
        IReadOnlyList<EpgProgramme> news = guide.GetProgrammes("news.one");
        news.Should().HaveCount(2);
        news[0].Title.Should().Be("Evening News");
        news[0].Description.Should().Be("Daily news roundup.");
        news[0].Category.Should().Be("News");
        news[0].IconUrl.Should().Be("https://example.test/news.png");
        news[1].Title.Should().Be("Weather");
        news[1].Description.Should().BeNull();
        news[1].Category.Should().BeNull();
        news[1].IconUrl.Should().BeNull();
    }

    [Fact]
    public void Should_ConvertOffsetDatesToUtc_When_DateHasOffset()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, SampleXmlTv);

        EpgProgramme programme = guide.GetProgrammes("news.one")[0];
        programme.Start.Should().Be(new DateTimeOffset(2026, 12, 9, 18, 30, 0, TimeSpan.Zero));
        programme.End.Should().Be(new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Should_UseUtc_When_DateHasZuluOrNoOffset()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, SampleXmlTv);

        IReadOnlyList<EpgProgramme> sport = guide.GetProgrammes("sport.one");
        sport.Should().HaveCount(2);
        sport[0].Title.Should().Be("Match of the Day");
        sport[0].Start.Should().Be(new DateTimeOffset(2026, 12, 9, 18, 0, 0, TimeSpan.Zero));
        sport[1].Title.Should().Be("Highlights");
        sport[1].Start.Should().Be(new DateTimeOffset(2026, 12, 9, 18, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Should_OrderProgrammesByStart_When_ProgrammesAreOutOfOrder()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <tv>
              <programme start="20261209200000Z" stop="20261209210000Z" channel="a.one"><title>Late</title></programme>
              <programme start="20261209180000Z" stop="20261209190000Z" channel="a.one"><title>Early</title></programme>
            </tv>
            """;
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, xml);

        guide.GetProgrammes("a.one").Select(programme => programme.Title).Should().Equal("Early", "Late");
    }

    [Fact]
    public void Should_ReturnEmptyList_When_ChannelHasNoProgrammes()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, SampleXmlTv);

        guide.GetProgrammes("empty.one").Should().BeEmpty();
        guide.HasChannel("empty.one").Should().BeFalse();
    }

    [Fact]
    public void Should_SkipInvalidProgrammes_When_ProgrammeMissesRequiredData()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, SampleXmlTv);

        guide.GetProgrammes("sport.one").Select(programme => programme.Title).Should().NotContain("Skipped", "No Channel");
    }

    [Fact]
    public void Should_UseInjectedTimeProvider_When_LoadedAtIsRead()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = Parse(parser, SampleXmlTv);

        guide.LoadedAt.Should().Be(FixedNow);
    }

    [Fact]
    public void Should_ThrowInvalidDataException_When_RootIsNotTv()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        Action act = () => Parse(parser, "<html><body>Not XMLTV</body></html>");

        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Should_ThrowInvalidDataException_When_XmlIsMalformed()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        Action act = () => Parse(parser, "<tv><programme>");

        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Should_ParseProgrammes_When_XmlIsGzipped()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        EpgGuide guide = ParseGzipped(parser, SampleXmlTv);

        guide.GetProgrammes("news.one").Should().HaveCount(2);
        guide.GetProgrammes("news.one")[0].Title.Should().Be("Evening News");
    }

    [Fact]
    public void Should_ParseProgrammes_When_GzippedStreamIsNotSeekable()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));

        using var gzipped = new MemoryStream();
        using (var gzip = new GZipStream(gzipped, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(SampleXmlTv));
        }

        gzipped.Position = 0;
        EpgGuide guide = parser.Parse(new NonSeekableStream(gzipped), CancellationToken.None);

        guide.GetProgrammes("news.one").Should().HaveCount(2);
        guide.GetProgrammes("news.one")[0].Title.Should().Be("Evening News");
    }


    // Un offset imposible (+15:00) descarta solo ese programa, no
    // tumba la guía entera.
    [Fact]
    public void Should_SkipProgramme_When_OffsetIsBeyondFourteenHours()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));
        const string xml = """
            <tv>
              <programme start="20261209180000 +1500" stop="20261209190000 +1500" channel="News.One">
                <title>Imposible</title>
              </programme>
              <programme start="20261209180000 +1400" stop="20261209190000 +1400" channel="News.One">
                <title>Valido</title>
              </programme>
            </tv>
            """;

        EpgGuide guide = Parse(parser, xml);

        guide.GetProgrammes("news.one").Should().ContainSingle()
            .Which.Title.Should().Be("Valido");
    }

    // El DOCTYPE típico de las guías XMLTV reales se ignora (no se
    // resuelve el DTD externo) y la guía carga igual.
    [Fact]
    public void Should_Parse_When_DocumentDeclaresDoctype()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow));
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE tv SYSTEM "xmltv.dtd">
            <tv>
              <programme start="20261209180000 +0100" stop="20261209190000 +0100" channel="News.One">
                <title>Noticias</title>
              </programme>
            </tv>
            """;

        EpgGuide guide = Parse(parser, xml);

        guide.GetProgrammes("news.one").Should().ContainSingle()
            .Which.Title.Should().Be("Noticias");
    }

    // OQ-5: guía que supera el tope descomprimido se rechaza.
    [Fact]
    public void Should_Throw_When_PlainGuideExceedsSizeCap()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow), maxDecompressedBytes: 64);

        Action act = () => Parse(parser, SampleXmlTv);

        act.Should().Throw<Exception>().WithMessage("*tamaño máximo*");
    }

    [Fact]
    public void Should_Throw_When_GzippedGuideExceedsSizeCap()
    {
        var parser = new XmlTvParser(new FixedTimeProvider(FixedNow), maxDecompressedBytes: 64);

        Action act = () => ParseGzipped(parser, SampleXmlTv);

        act.Should().Throw<Exception>().WithMessage("*tamaño máximo*");
    }

    [Fact]
    public void Should_HaveCapOf200Megabytes_When_ParserIsCreated() =>
        XmlTvParser.MaxDecompressedBytes.Should().Be(200L * 1024 * 1024);

    private static EpgGuide Parse(XmlTvParser parser, string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return parser.Parse(stream, CancellationToken.None);
    }

    private static EpgGuide ParseGzipped(XmlTvParser parser, string xml)
    {
        using var gzipped = new MemoryStream();
        using (var gzip = new GZipStream(gzipped, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(xml));
        }

        gzipped.Position = 0;
        return parser.Parse(gzipped, CancellationToken.None);
    }

    private sealed class NonSeekableStream : Stream
    {
        private readonly Stream _inner;

        public NonSeekableStream(Stream inner)
        {
            _inner = inner;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
