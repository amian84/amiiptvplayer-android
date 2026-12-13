using System.Collections.Immutable;
using AmiIptvParser;

namespace AmiIptvPlayer.UnitTests;

// Catálogos de AmiIptvParser para los tests: el motor es el de la
// librería, así que las listas de prueba se construyen como entradas
// del catálogo, con el mismo orden de argumentos que tenía el modelo
// propio anterior para que las fixtures se lean igual.
internal static class TestCatalog
{
    public static PlaylistEntry Entry(
        int number,
        string title,
        Uri url,
        string? logoUrl,
        string? group,
        ContentKind kind,
        string? tvgId,
        TimeSpan? duration) =>
        new(number, title, url, tvgId, tvgName: null, logoUrl, group, duration, kind);

    public static PlaylistCatalog Catalog(params PlaylistEntry[] entries) =>
        new(
            new M3uPlaylist([.. entries], ImmutableDictionary<string, string>.Empty),
            PlaylistCatalogOptions.Default,
            loadedAt: null);

    public static PlaylistCatalog Catalog(
        PlaylistCatalogOptions options,
        DateTimeOffset? loadedAt,
        params PlaylistEntry[] entries) =>
        new(
            new M3uPlaylist([.. entries], ImmutableDictionary<string, string>.Empty),
            options,
            loadedAt);
}
