using System.Globalization;
using Microsoft.Maui.Controls;

namespace AmiIptvPlayer.App.Views.Controls;

// Pósters de Cine (pauta 44b): la carátula de una película/serie es una
// URL remota del M3U. Sin caché explícita, el Image creado a partir del
// string se volvía a descargar en cada navegación y, mientras cargaba o
// si fallaba, solo se veía el fondo negro del marco. Este converter
// devuelve un UriImageSource con caché en disco (30 días) para que la
// segunda visita no descargue nada, y null cuando no hay URL válida,
// para que se vea el fondo del color de tarjeta del marco en vez de
// negro. Solo ida: nunca se convierte de vuelta.
public sealed class CachedImageSourceConverter : IValueConverter
{
    // Validez de la caché de pósters en disco. Las carátulas del M3U
    // cambian poco; 30 días evita descargas en cada navegación sin
    // dejar imágenes obsoletas para siempre.
    public static TimeSpan CacheValidity { get; } = TimeSpan.FromDays(30);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string url || string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        return new UriImageSource
        {
            Uri = uri,
            CachingEnabled = true,
            CacheValidity = CacheValidity,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("CachedImageSourceConverter is one-way.");
}
