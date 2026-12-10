using AmiIptvPlayer.App.Views;

namespace AmiIptvPlayer.App;

public sealed partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        VersionLabel.Text = $"Versión {AppInfo.VersionString}";
        Routing.RegisterRoute(nameof(PlayerPage), typeof(PlayerPage));
        Routing.RegisterRoute(nameof(AddPlaylistPage), typeof(AddPlaylistPage));
        Routing.RegisterRoute(nameof(ThemesPage), typeof(ThemesPage));
        Routing.RegisterRoute(nameof(SeriesDetailPage), typeof(SeriesDetailPage));
        Routing.RegisterRoute(nameof(MovieDetailPage), typeof(MovieDetailPage));
        Routing.RegisterRoute(nameof(EpisodeDetailPage), typeof(EpisodeDetailPage));
        Routing.RegisterRoute(nameof(MoviesAllPage), typeof(MoviesAllPage));
    }
}
