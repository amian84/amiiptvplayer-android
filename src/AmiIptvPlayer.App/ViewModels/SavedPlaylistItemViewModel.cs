using System.Windows.Input;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.ViewModels;

public sealed class SavedPlaylistItemViewModel
{
    public SavedPlaylistItemViewModel(
        SavedPlaylist playlist,
        ICommand setActiveCommand,
        ICommand deleteCommand)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(setActiveCommand);
        ArgumentNullException.ThrowIfNull(deleteCommand);
        SavedPlaylist = playlist;
        SetActiveCommand = setActiveCommand;
        DeleteCommand = deleteCommand;
    }

    public SavedPlaylist SavedPlaylist { get; }

    public string Name => SavedPlaylist.Name;

    public string Url => SavedPlaylist.Url.ToString();

    public ICommand SetActiveCommand { get; }

    public ICommand DeleteCommand { get; }
}
