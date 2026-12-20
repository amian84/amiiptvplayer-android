namespace AmiIptvPlayer.App.ViewModels;

// Siguiente episodio de una serie (pauta 51): temporadas ya
// ordenadas (primera temporada primero) y, dentro de cada una,
// los números de entrada de sus episodios visibles ya ordenados y
// sin variantes repetidas. Lógica pura sobre números: quien llama
// (ChannelsViewModel) construye el orden desde el catálogo y crea
// solo el item del episodio devuelto.
public static class EpisodeNavigator
{
    // Episodio siguiente al actual: el siguiente de su temporada y,
    // si no hay, el primero de la siguiente temporada que tenga
    // episodios. Null si es el último o no está en la serie.
    public static int? NextEntryNumber(
        IReadOnlyList<IReadOnlyList<int>> seasonsInOrder,
        int currentEntryNumber)
    {
        ArgumentNullException.ThrowIfNull(seasonsInOrder);
        for (int season = 0; season < seasonsInOrder.Count; season++)
        {
            IReadOnlyList<int> episodes = seasonsInOrder[season];
            for (int episode = 0; episode < episodes.Count; episode++)
            {
                if (episodes[episode] != currentEntryNumber)
                {
                    continue;
                }

                if (episode + 1 < episodes.Count)
                {
                    return episodes[episode + 1];
                }

                for (int nextSeason = season + 1; nextSeason < seasonsInOrder.Count; nextSeason++)
                {
                    if (seasonsInOrder[nextSeason].Count > 0)
                    {
                        return seasonsInOrder[nextSeason][0];
                    }
                }

                return null;
            }
        }

        return null;
    }

    // Primer episodio de la serie (primera temporada con episodios
    // visibles), o null si no hay ninguno.
    public static int? FirstEntryNumber(IReadOnlyList<IReadOnlyList<int>> seasonsInOrder)
    {
        ArgumentNullException.ThrowIfNull(seasonsInOrder);
        foreach (IReadOnlyList<int> season in seasonsInOrder)
        {
            if (season.Count > 0)
            {
                return season[0];
            }
        }

        return null;
    }
}
