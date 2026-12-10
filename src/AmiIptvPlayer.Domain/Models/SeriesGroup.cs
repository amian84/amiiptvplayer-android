namespace AmiIptvPlayer.Domain.Models;

// Una serie agrupada: un único elemento por título base, con sus
// temporadas y episodios. Key es el título base normalizado (sin tildes
// ni mayúsculas) y sirve para buscar la serie, p. ej. al navegar a su
// detalle. Sin TMDB: solo datos del M3U.
public sealed record SeriesGroup(
    string Key,
    string Title,
    string? LogoUrl,
    IReadOnlyList<SeriesSeason> Seasons)
{
    public int EpisodeCount => Seasons.Sum(season => season.Episodes.Count);

    public int SeasonCount => Seasons.Count;
}
