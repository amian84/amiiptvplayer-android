using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.ViewModels;

public sealed class SavedPlaylistItemViewModel
{
    public SavedPlaylistItemViewModel(
        SavedPlaylist playlist,
        ICommand setActiveCommand,
        ICommand editCommand,
        ICommand deleteCommand,
        bool isActive)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(setActiveCommand);
        ArgumentNullException.ThrowIfNull(editCommand);
        ArgumentNullException.ThrowIfNull(deleteCommand);
        SavedPlaylist = playlist;
        SetActiveCommand = setActiveCommand;
        EditCommand = editCommand;
        DeleteCommand = deleteCommand;
        IsActive = isActive;
    }

    public SavedPlaylist SavedPlaylist { get; }

    public string Name => SavedPlaylist.Name;

    // Solo el servidor: la URL completa de una lista Xtream lleva
    // usuario y contraseña en la query y no debe verse en la tarjeta
    // (capturas, miradas por encima del hombro). La URL entera solo
    // se ve en el formulario al editar la lista.
    public string Host => SavedPlaylist.Url.Host;

    // Solo hay una lista activa: la tarjeta de la activa lleva la marca
    // «Activa» y su botón de activar queda deshabilitado (pauta 63),
    // con el texto «Activa» en vez de «Activar», para que se vea que
    // no se puede clicar porque ya es la activa. Los items se recrean
    // al recargar las listas, así que el valor se fija al crear.
    public bool IsActive { get; }

    public bool IsNotActive => !IsActive;

    public string ActivateButtonText => IsActive ? "Activa" : "Activar";

    public ICommand SetActiveCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }
}
