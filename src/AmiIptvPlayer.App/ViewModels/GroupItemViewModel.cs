using System.Windows.Input;

namespace AmiIptvPlayer.App.ViewModels;

public sealed class GroupItemViewModel
{
    public GroupItemViewModel(string name, ICommand selectCommand)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(selectCommand);
        Name = name;
        SelectCommand = selectCommand;
    }

    public string Name { get; }

    public ICommand SelectCommand { get; }
}
