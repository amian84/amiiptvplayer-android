namespace AmiIptvPlayer.App.Services;

// Llevar una acción al hilo de UI de la plataforma: los
// temporizadores del OSD vencen en un hilo del pool y tocar
// propiedades ligadas desde ahí no es seguro.
public interface IUiDispatcher
{
    void Dispatch(Action action);
}
