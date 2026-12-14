namespace AmiIptvPlayer.Domain.Models;

// Resolución persistida de un canal de la lista a su canal EPG: la clave
// es la URL del stream (identidad estable del canal en la lista) y el
// valor el id del canal en la guía EPG tal como viene del XMLTV.
public sealed record EpgChannelMatch(
    string StreamUrl,
    string EpgChannelId)
{
    // ToString redactado: la URL del stream puede llevar
    // credenciales y nunca debe salir en un log o mensaje.
    public override string ToString() =>
        $"EpgChannelMatch {{ StreamUrlHost = {HostOf(StreamUrl)}, EpgChannelId = {EpgChannelId} }}";

    private static string? HostOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : null;
}
