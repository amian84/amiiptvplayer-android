namespace AmiIptvPlayer.Domain.Models;

// Una temporada de una serie, con sus episodios en orden. Number es null
// cuando ningún episodio trae código SxxEyy ("Sin temporada").
public sealed record SeriesSeason(
    int? Number,
    string Label,
    IReadOnlyList<Channel> Episodes);
