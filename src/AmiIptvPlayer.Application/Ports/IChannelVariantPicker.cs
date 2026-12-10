using AmiIptvPlayer.Domain.Models;

namespace AmiIptvPlayer.Application.Ports;

// Selector de variante cuando un canal agrupado tiene más de una:
// muestra las variantes y devuelve la elegida, o null si el usuario
// cancela. Con una sola variante no se llama: se reproduce directo.
public interface IChannelVariantPicker
{
    Task<Channel?> PickVariantAsync(IReadOnlyList<Channel> variants, CancellationToken cancellationToken);
}
