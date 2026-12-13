using Android.App;
using Android.Content.PM;
using Android.Views;
using Java.Interop;

namespace AmiIptvPlayer.App.Platforms.Android;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class MainActivity : MauiAppCompatActivity
{
    // Flags de SystemUiFlags que pone la pantalla completa en Android
    // anterior a 30: al salir solo se quitan estos, sin pisar cualquier
    // otro flag que la app hubiera puesto.
    private const SystemUiFlags PlayerSystemUiFlags =
        SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.ImmersiveSticky;

    // El reproductor siempre se ve a pantalla completa en horizontal,
    // a cualquiera de los dos lados según el sensor (SensorLandscape).
    public void SetPlayerFullscreen(bool fullscreen)
    {
        if (fullscreen)
        {
            RequestedOrientation = ScreenOrientation.SensorLandscape;
            Window?.AddFlags(WindowManagerFlags.Fullscreen);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                IWindowInsetsController? controller = Window?.InsetsController;
                if (controller is not null)
                {
                    // Inmersivo: las barras solo reaparecen con un gesto y
                    // se vuelven a ocultar solas.
                    controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                    controller.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                }
            }
            else if (Window?.DecorView is { } decorView)
            {
                decorView.SystemUiFlags |= PlayerSystemUiFlags;
            }
        }
        else
        {
            RequestedOrientation = ScreenOrientation.Unspecified;
            Window?.ClearFlags(WindowManagerFlags.Fullscreen);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                IWindowInsetsController? controller = Window?.InsetsController;
                if (controller is not null)
                {
                    controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowBarsByTouch;
                    controller.Show(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                }
            }
            else if (Window?.DecorView is { } decorView)
            {
                // Solo se quitan los flags de la pantalla completa: el
                // resto de SystemUiFlags queda como estaba.
                decorView.SystemUiFlags &= ~PlayerSystemUiFlags;
            }
        }
    }
}
