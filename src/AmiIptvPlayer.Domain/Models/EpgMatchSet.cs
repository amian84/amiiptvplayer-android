namespace AmiIptvPlayer.Domain.Models;

// Matching canal de la lista -> canal EPG guardado en local, para no
// recalcularlo en cada carga. Solo es válido para la lista (PlaylistId),
// la guía (EpgLoadedAt) y la fuente EPG (SourceHash, hash de la URL
// efectiva) con las que se calculó: si cambia cualquiera, hay que
// regenerarlo. El hash importa al cambiar de modo o de lista activa,
// porque la guía nueva podría tener la misma fecha que la anterior.
public sealed record EpgMatchSet(
    string PlaylistId,
    DateTimeOffset EpgLoadedAt,
    IReadOnlyList<EpgChannelMatch> Matches,
    string? SourceHash = null);
