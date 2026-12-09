using AmiIptvPlayer.App.Views;

namespace AmiIptvPlayer.App;

public sealed partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute(nameof(PlayerPage), typeof(PlayerPage));
        Routing.RegisterRoute(nameof(AddPlaylistPage), typeof(AddPlaylistPage));
        Routing.RegisterRoute(nameof(ThemesPage), typeof(ThemesPage));
    }
}
