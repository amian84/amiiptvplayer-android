using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Services;

// Selector de variante con el ActionSheet del sistema: muestra el
// título de cada variante y devuelve la elegida, o null si el usuario
// cancela. Con una sola variante no pregunta: devuelve esa.
public sealed class ShellChannelVariantPicker : IChannelVariantPicker
{
    private const string Title = "Elige la variante";
    private const string CancelLabel = "Cancelar";

    public async Task<Channel?> PickVariantAsync(IReadOnlyList<Channel> variants, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variants);
        cancellationToken.ThrowIfCancellationRequested();
        if (variants.Count == 0)
        {
            return null;
        }

        if (variants.Count == 1)
        {
            return variants[0];
        }

        string[] titles = variants.Select(variant => variant.Title).ToArray();
        string? chosen = await Shell.Current.DisplayActionSheetAsync(Title, CancelLabel, null, titles);
        if (string.IsNullOrWhiteSpace(chosen) || chosen == CancelLabel)
        {
            return null;
        }

        return variants.FirstOrDefault(variant => variant.Title == chosen);
    }
}
