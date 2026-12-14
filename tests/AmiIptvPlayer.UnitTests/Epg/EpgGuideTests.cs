using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Epg;

public sealed class EpgGuideTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Should_ReturnLiveProgramme_When_MomentIsInsideProgramme()
    {
        EpgGuide guide = CreateGuide();

        EpgProgramme? current = guide.GetCurrent("news.one", Day.AddMinutes(45));

        current?.Title.Should().Be("Evening News");
    }

    [Fact]
    public void Should_ReturnNull_When_NoProgrammeIsLiveAtMoment()
    {
        EpgGuide guide = CreateGuide();

        guide.GetCurrent("news.one", Day.AddHours(3)).Should().BeNull();
        guide.GetCurrent("news.one", Day.AddMinutes(30).AddSeconds(-1)).Should().BeNull();
    }

    [Fact]
    public void Should_ReturnEmptyList_When_ChannelHasNoProgrammes()
    {
        EpgGuide guide = CreateGuide();

        guide.GetProgrammes("missing.one").Should().BeEmpty();
        guide.HasChannel("missing.one").Should().BeFalse();
        guide.HasChannel("news.one").Should().BeTrue();
    }

    [Fact]
    public void Should_ReturnHalfProgress_When_MomentIsAtMidpoint()
    {
        EpgProgramme programme = CreateProgramme();

        programme.ProgressAt(Day.AddMinutes(45)).Should().Be(0.5);
    }

    [Fact]
    public void Should_ReturnNullProgress_When_ProgrammeIsNotLive()
    {
        EpgProgramme programme = CreateProgramme();

        programme.ProgressAt(Day.AddMinutes(-1)).Should().BeNull();
        programme.ProgressAt(Day.AddMinutes(60)).Should().BeNull();
    }

    [Fact]
    public void Should_ReturnBoundaryProgress_When_MomentIsAtStartOrEnd()
    {
        EpgProgramme programme = CreateProgramme();

        programme.IsLiveAt(Day.AddMinutes(30)).Should().BeTrue();
        programme.ProgressAt(Day.AddMinutes(30)).Should().Be(0);
        programme.IsLiveAt(Day.AddMinutes(60)).Should().BeFalse();
    }

    private static EpgGuide CreateGuide()
    {
        var programmes = new Dictionary<string, IReadOnlyList<EpgProgramme>>
        {
            ["news.one"] = new List<EpgProgramme>
            {
                CreateProgramme(),
                new EpgProgramme("news.one", "Weather", Day.AddHours(1), Day.AddHours(1).AddMinutes(30), null, null, null),
            },
        };
        return new EpgGuide(programmes, Day);
    }

    private static EpgProgramme CreateProgramme() =>
        new("news.one", "Evening News", Day.AddMinutes(30), Day.AddMinutes(60), "Daily news roundup.", "News", null);
}
