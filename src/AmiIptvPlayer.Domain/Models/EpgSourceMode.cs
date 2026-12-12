namespace AmiIptvPlayer.Domain.Models;

// Fuente de la guía EPG elegida en Ajustes (pauta 60): por defecto se
// usa la guía del servidor de la lista activa, derivada de su URL; en
// custom se usa la URL XMLTV escrita por el usuario.
public enum EpgSourceMode
{
    Default,
    Custom,
}
