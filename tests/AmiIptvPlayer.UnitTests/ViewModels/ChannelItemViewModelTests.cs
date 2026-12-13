using System.Windows.Input;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using NSubstitute;
using Xunit;
using DomainContentKind = AmiIptvPlayer.Domain.Models.ContentKind;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Pauta 57: la estrella de favorito sale hueca cuando el canal no
// está en favoritos y rellena cuando sí. Antes la fila pintaba
// siempre "★" fijo, sin mirar el estado real del item.
public sealed class ChannelItemViewModelTests
{
    private static ChannelItemViewModel ChannelItem() =>
        new(
            new Channel(1, "AXN HD", new Uri("https://example.test/axn.m3u8"), null, "Spain", DomainContentKind.Live, null, null),
            Substitute.For<ICommand>());

    [Fact]
    public void Should_ShowHollowStar_When_ChannelIsNotFavourite()
    {
        ChannelItemViewModel item = ChannelItem();

        item.IsFavourite.Should().BeFalse();
        item.FavouriteStarGlyph.Should().Be("☆");
    }

    [Fact]
    public void Should_ShowFilledStar_When_ChannelIsFavourite()
    {
        ChannelItemViewModel item = ChannelItem();

        item.IsFavourite = true;

        item.FavouriteStarGlyph.Should().Be("★");
    }

    [Fact]
    public void Should_NotifyStarGlyphChange_When_FavouriteIsToggled()
    {
        ChannelItemViewModel item = ChannelItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        item.IsFavourite = true;
        item.IsFavourite = false;

        changed.Should().Contain(nameof(ChannelItemViewModel.FavouriteStarGlyph));
        item.FavouriteStarGlyph.Should().Be("☆");
    }

    // Pauta 74: el título del programa se muestra en la fila aunque la
    // guía no traiga imagen; el marco de imagen solo sale con imagen.
    [Fact]
    public void Should_ShowProgrammeTitleWithoutIcon_When_GuideHasNoImage()
    {
        ChannelItemViewModel item = ChannelItem();
        item.CurrentProgrammeTitle = "Telediario";
        item.HasEpgProgramme = true;
        item.EpgIconUrl = null;

        item.HasEpgProgramme.Should().BeTrue();
        item.CurrentProgrammeTitle.Should().Be("Telediario");
        item.HasEpgIcon.Should().BeFalse();

        item.EpgIconUrl = "https://example.test/programa.png";

        item.HasEpgIcon.Should().BeTrue();
    }
}
