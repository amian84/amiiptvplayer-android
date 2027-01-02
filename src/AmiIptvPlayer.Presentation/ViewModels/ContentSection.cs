namespace AmiIptvPlayer.App.ViewModels;

// One horizontal carousel section (Top 10, recientes, un grupo) of
// películas o series, built only from the M3U list data. No TMDB yet.
public sealed record ContentSection(
    string Title,
    IReadOnlyList<ChannelItemViewModel> Items);
