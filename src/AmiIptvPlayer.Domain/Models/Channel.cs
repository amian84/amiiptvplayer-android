namespace AmiIptvPlayer.Domain.Models;

// Canal tal como lo usa la app (fila visible, reproductor, favoritos,
// matching EPG): se crea solo para los elementos de la ventana que se
// muestra (pauta 70), mapeado desde la entrada del catálogo de
// AmiIptvParser con la URL del stream ya resuelta contra la URL de la
// lista. El motor (carga, agrupación, filtros y consultas por ventana)
// es el de la librería; esto es solo el modelo de la app.
public sealed record Channel(
    int Number,
    string Title,
    Uri StreamUrl,
    string? LogoUrl,
    string? Group,
    ContentKind Kind,
    string? TvgId,
    TimeSpan? Duration);
