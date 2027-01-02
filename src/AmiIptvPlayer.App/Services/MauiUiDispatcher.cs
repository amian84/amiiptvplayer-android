using Microsoft.Maui.ApplicationModel;

namespace AmiIptvPlayer.App.Services;

// Despachador al hilo principal de MAUI para el OSD, con el
// mismo comportamiento que tenía el ViewModel: si ya estamos en
// el hilo principal se aplica en el acto y sin plataforma se
// aplica en el hilo que llama en vez de reventar.
public sealed class MauiUiDispatcher : IUiDispatcher
{
    public void Dispatch(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            if (MainThread.IsMainThread)
            {
                action();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(action);
            }
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException
            or NotImplementedException)
        {
            action();
        }
    }
}
