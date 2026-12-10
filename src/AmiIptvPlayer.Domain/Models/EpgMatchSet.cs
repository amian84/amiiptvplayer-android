namespace AmiIptvPlayer.Domain.Models;

// Matching canal de la lista -> canal EPG guardado en local, para no
// recalcularlo en cada carga. Solo es válido para la lista (PlaylistId) y
// la guía (EpgLoadedAt) con las que se calculó: si cambia cualquiera de
// las dos, hay que regenerarlo.
public sealed record EpgMatchSet(
    string PlaylistId,
    DateTimeOffset EpgLoadedAt,
    IReadOnlyList<EpgChannelMatch> Matches);
