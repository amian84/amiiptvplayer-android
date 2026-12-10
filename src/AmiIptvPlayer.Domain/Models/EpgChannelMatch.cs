namespace AmiIptvPlayer.Domain.Models;

// Resolución persistida de un canal de la lista a su canal EPG: la clave
// es la URL del stream (identidad estable del canal en la lista) y el
// valor el id del canal en la guía EPG tal como viene del XMLTV.
public sealed record EpgChannelMatch(
    string StreamUrl,
    string EpgChannelId);
