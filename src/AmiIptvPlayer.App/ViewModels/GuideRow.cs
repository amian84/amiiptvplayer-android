using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.ViewModels;

// Una fila de la parrilla de la Guía: un canal y sus programas en la
// ventana de tiempo visible.
public sealed record GuideRow(
    ChannelItemViewModel Channel,
    IReadOnlyList<GuideProgrammeItem> Programmes);

// Un programa de la parrilla, con el ancho proporcional a su duración
// (3 dp por minuto, mínimo 60 dp) para que se vea la parrilla por horas.
public sealed record GuideProgrammeItem(
    ChannelItemViewModel Channel,
    EpgProgramme Programme,
    double Width,
    bool IsLive,
    ICommand SelectCommand)
{
    public string Title => Programme.Title;

    public string TimeRange => $"{Programme.Start:HH:mm} - {Programme.End:HH:mm}";
}
