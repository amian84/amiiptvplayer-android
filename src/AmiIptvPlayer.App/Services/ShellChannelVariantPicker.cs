using AmiIptvPlayer.Application.Ports;

namespace AmiIptvPlayer.App.Services;

// Selector de variante con el ActionSheet del sistema: muestra una
// etiqueta por variante y devuelve el índice de la elegida, o null si
// el usuario cancela. Las etiquetas las genera AmiIptvParser
// (ChannelGrouping.VariantLabels) y son únicas aunque los títulos se
// repitan (grupo entre paréntesis y, si hace falta, numeración): la
// elección se resuelve por índice, porque antes se mostraba el título
// tal cual y con "AXN HD" repetido siempre salía la misma variante,
// tocaras la que tocaras.
public sealed class ShellChannelVariantPicker : IChannelVariantPicker
{
    private const string Title = "Elige la variante";
    private const string CancelLabel = "Cancelar";

    public async Task<int?> PickVariantAsync(IReadOnlyList<string> variantLabels, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantLabels);
        cancellationToken.ThrowIfCancellationRequested();
        if (variantLabels.Count == 0)
        {
            return null;
        }

        if (variantLabels.Count == 1)
        {
            return 0;
        }

        Shell? shell = Shell.Current;
        if (shell is null)
        {
            // Sin Shell no hay donde mostrar la hoja: se trata como
            // cancelación en vez de lanzar NullReferenceException.
            return null;
        }

        string[] labels = variantLabels.ToArray();
        string? chosen = await shell.DisplayActionSheetAsync(Title, CancelLabel, null, labels);
        // Cancelado con la hoja abierta: no se devuelve la variante
        // elegida como si nada.
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(chosen) || chosen == CancelLabel)
        {
            return null;
        }

        int index = Array.IndexOf(labels, chosen);
        return index < 0 ? null : index;
    }
}
