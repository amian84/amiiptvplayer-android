using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Channels;
using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.App.Services;

// Selector de variante con el ActionSheet del sistema: muestra una
// etiqueta por variante y devuelve la elegida, o null si el usuario
// cancela. Con una sola variante no pregunta: devuelve esa. Las
// etiquetas las genera ChannelGrouping.VariantLabels (pauta 56) y son
// únicas aunque los títulos se repitan (grupo entre paréntesis y, si
// hace falta, numeración): antes se mostraba el título tal cual y la
// elección se resolvía a la primera variante con ese título, así que
// con "AXN HD" repetido siempre salía la misma, tocaras la que
// tocaras.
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

        string[] labels = ChannelGrouping.VariantLabels(variants).ToArray();
        string? chosen = await Shell.Current.DisplayActionSheetAsync(Title, CancelLabel, null, labels);
        if (string.IsNullOrWhiteSpace(chosen) || chosen == CancelLabel)
        {
            return null;
        }

        int index = Array.IndexOf(labels, chosen);
        return index < 0 ? null : variants[index];
    }
}
