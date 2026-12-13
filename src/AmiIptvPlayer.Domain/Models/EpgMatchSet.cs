namespace AmiIptvPlayer.Domain.Models;

// Matching canal de la lista -> canal EPG guardado en local, para no
// recalcularlo en cada carga. Solo es válido para la lista (PlaylistId)
// y la fuente EPG (SourceHash, hash de la URL efectiva) con las que se
// calculó, y para una guía con los mismos ids de canal
// (ChannelIdsHash, pauta 71): redescargar la misma guía con fecha
// nueva no invalida el matching. ChannelIdsHash es nullable por
// compatibilidad con los ficheros anteriores a la pauta 71; sin él se
// exige la misma fecha de guía (EpgLoadedAt), como hasta ahora. Un
// matching vacío también se guarda: «ningún canal casa» es un
// resultado válido y no hay que recalcularlo en cada arranque.
public sealed record EpgMatchSet(
    string PlaylistId,
    DateTimeOffset EpgLoadedAt,
    IReadOnlyList<EpgChannelMatch> Matches,
    string? SourceHash = null,
    string? ChannelIdsHash = null);
