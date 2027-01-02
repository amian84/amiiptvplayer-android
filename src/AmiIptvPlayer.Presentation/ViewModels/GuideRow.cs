namespace AmiIptvPlayer.App.ViewModels;

// Una fila de la parrilla de la Guía: un canal y sus programas en la
// ventana de tiempo visible.
public sealed record GuideRow(
    ChannelItemViewModel Channel,
    IReadOnlyList<GuideProgrammeItem> Programmes);
