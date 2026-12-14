namespace AmiIptvPlayer.Application.Ports;

// Selector de variante cuando un canal agrupado tiene más de una:
// muestra las etiquetas únicas de las variantes (las genera
// AmiIptvParser, ChannelGrouping.VariantLabels) y devuelve el índice
// de la elegida, o null si el usuario cancela. Por índice, no por
// título: con títulos repetidos («AXN HD» en varios grupos) elegir
// por título reproducía siempre la primera. Con una sola variante no
// se llama: se reproduce directo.
public interface IChannelVariantPicker
{
    Task<int?> PickVariantAsync(IReadOnlyList<string> variantLabels, CancellationToken cancellationToken);
}
