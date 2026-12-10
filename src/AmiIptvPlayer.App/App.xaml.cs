using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.App.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AmiIptvPlayer.App;

public sealed partial class App : Microsoft.Maui.Controls.Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState) => new(new AppShell());

    // Al salir de la app se hace stop del reproductor: ningún canal sigue
    // sonando en segundo plano. El canal se conserva en el coordinador
    // para reanudarlo al volver a una vista con reproductor.
    protected override void OnSleep()
    {
        base.OnSleep();
        PlaybackCoordinatorOrNull()?.StopAll();
    }

    // Al volver a la app, si la vista visible tiene reproductor se reanuda
    // lo que estaba sonando; en una vista sin reproductor no se reanuda
    // nada. Es el respaldo del OnAppearing de cada página por si este no
    // se vuelve a disparar al regresar del fondo.
    protected override void OnResume()
    {
        base.OnResume();
        if (PlaybackCoordinatorOrNull() is null)
        {
            return;
        }

        if (Shell.Current?.CurrentPage is PlayerPage { BindingContext: PlayerViewModel playerViewModel })
        {
            playerViewModel.ResumeFullscreen();
        }
        else if (Shell.Current?.CurrentPage is HomePage { BindingContext: ChannelsViewModel channelsViewModel })
        {
            channelsViewModel.ResumeInline();
        }
    }

    private IPlaybackCoordinator? PlaybackCoordinatorOrNull() =>
        Handler?.MauiContext?.Services.GetService<IPlaybackCoordinator>();
}
