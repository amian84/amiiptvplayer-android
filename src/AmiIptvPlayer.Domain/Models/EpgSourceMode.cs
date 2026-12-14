namespace AmiIptvPlayer.Domain.Models;

// Fuente de la guía EPG de cada lista (pautas 60, 69 y 72): se elige
// en el formulario de añadir/editar de «Mis listas». Por defecto se
// usa la guía del servidor de esa lista, derivada de su URL; en
// custom se usa la URL XMLTV escrita por el usuario para esa lista.
public enum EpgSourceMode
{
    Default,
    Custom,
}
