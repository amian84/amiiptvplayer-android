namespace AmiIptvPlayer.Infrastructure.Epg;

// La guía descargada supera el tamaño máximo admitido (200 MB
// descomprimidos, decisión OQ-5 de David): se rechaza entera y no
// se aplica, en vez de agotar la memoria parseándola.
internal sealed class EpgGuideTooLargeException : Exception
{
    public EpgGuideTooLargeException(long maxBytes)
        : base($"La guía EPG supera el tamaño máximo de {maxBytes} bytes.")
    {
        MaxBytes = maxBytes;
    }

    public long MaxBytes { get; }
}
