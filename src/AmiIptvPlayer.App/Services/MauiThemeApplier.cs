using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Services;

public sealed class MauiThemeApplier : IThemeApplier
{
    public Task ApplyAsync(ThemeChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        cancellationToken.ThrowIfCancellationRequested();

        if (Microsoft.Maui.Controls.Application.Current is null)
        {
            return Task.CompletedTask;
        }

        Microsoft.Maui.Controls.Application.Current.Resources["AccentColor"] = Color.FromArgb(choice.AccentHex);
        Microsoft.Maui.Controls.Application.Current.UserAppTheme = choice.IsDark ? AppTheme.Dark : AppTheme.Light;

        if (choice.IsDark)
        {
            Microsoft.Maui.Controls.Application.Current.Resources["PageBackgroundColor"] = Color.FromArgb("#121212");
            Microsoft.Maui.Controls.Application.Current.Resources["CardBackgroundColor"] = Color.FromArgb("#1E1E1E");
            Microsoft.Maui.Controls.Application.Current.Resources["PrimaryTextColor"] = Color.FromArgb("#FFFFFF");
            Microsoft.Maui.Controls.Application.Current.Resources["SecondaryTextColor"] = Color.FromArgb("#9E9E9E");
        }
        else
        {
            Microsoft.Maui.Controls.Application.Current.Resources["PageBackgroundColor"] = Color.FromArgb("#F5F5F5");
            Microsoft.Maui.Controls.Application.Current.Resources["CardBackgroundColor"] = Color.FromArgb("#FFFFFF");
            Microsoft.Maui.Controls.Application.Current.Resources["PrimaryTextColor"] = Color.FromArgb("#121212");
            Microsoft.Maui.Controls.Application.Current.Resources["SecondaryTextColor"] = Color.FromArgb("#616161");
        }

        return Task.CompletedTask;
    }
}
