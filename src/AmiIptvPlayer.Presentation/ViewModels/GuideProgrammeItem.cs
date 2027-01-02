using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.ViewModels;

// Un programa de la parrilla, con el ancho proporcional a su duración
// visible (3 dp por minuto, mínimo 60 dp, recortado a la ventana de
// la Guía) para que se vea la parrilla por horas. Las filas de
// canales que no casan con la EPG llevan un item placeholder con
// «EPG no encontrado para este canal» en vez de programas.
public sealed record GuideProgrammeItem(
    ChannelItemViewModel Channel,
    EpgProgramme Programme,
    double Width,
    bool IsLive,
    ICommand SelectCommand)
{
    // Texto del placeholder sin EPG; null en un programa real.
    public string? PlaceholderText { get; init; }

    // Desplazamiento en dp desde el inicio de la ventana visible
    // (3 dp por minuto hasta que empieza el programa).
    public double Offset { get; init; }

    public string Title => PlaceholderText ?? Programme.Title;

    public string TimeRange => PlaceholderText is not null
        ? string.Empty
        : $"{Programme.Start:HH:mm} - {Programme.End:HH:mm}";
}
