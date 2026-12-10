using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.ViewModels;

public sealed class SavedPlaylistItemViewModel
{
    public SavedPlaylistItemViewModel(
        SavedPlaylist playlist,
        ICommand setActiveCommand,
        ICommand deleteCommand,
        bool isActive)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(setActiveCommand);
        ArgumentNullException.ThrowIfNull(deleteCommand);
        SavedPlaylist = playlist;
        SetActiveCommand = setActiveCommand;
        DeleteCommand = deleteCommand;
        IsActive = isActive;
    }

    public SavedPlaylist SavedPlaylist { get; }

    public string Name => SavedPlaylist.Name;

    public string Url => SavedPlaylist.Url.ToString();

    // Solo hay una lista activa: la tarjeta de la activa lleva la marca
    // «Activa» y su botón de activar queda deshabilitado. Los items se
    // recrean al recargar las listas, así que el valor se fija al crear.
    public bool IsActive { get; }

    public bool IsNotActive => !IsActive;

    public ICommand SetActiveCommand { get; }

    public ICommand DeleteCommand { get; }
}
