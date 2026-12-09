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
    // El reproductor siempre se ve a pantalla completa en horizontal.
    public void SetPlayerFullscreen(bool fullscreen)
    {
        if (fullscreen)
        {
            RequestedOrientation = ScreenOrientation.Landscape;
            Window?.AddFlags(WindowManagerFlags.Fullscreen);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                Window?.InsetsController?.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            }
            else
            {
                Window?.DecorView.SystemUiFlags = SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.ImmersiveSticky;
            }
        }
        else
        {
            RequestedOrientation = ScreenOrientation.Unspecified;
            Window?.ClearFlags(WindowManagerFlags.Fullscreen);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                Window?.InsetsController?.Show(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            }
            else
            {
                Window?.DecorView.SystemUiFlags = SystemUiFlags.Visible;
            }
        }
    }
}
