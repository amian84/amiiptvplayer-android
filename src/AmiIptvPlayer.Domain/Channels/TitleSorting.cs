using System.Globalization;

namespace AmiIptvPlayer.Domain.Channels;

// Orden alfabético de títulos para las listas que lo piden (series y
// el «Ver todo» de Cine): sin distinguir mayúsculas ni tildes, con la
// cultura invariante para que el orden sea estable en cualquier equipo.
public static class TitleSorting
{
    public static IComparer<string> Comparer { get; } = Comparer<string>.Create(Compare);

    public static int Compare(string? left, string? right) =>
        CultureInfo.InvariantCulture.CompareInfo.Compare(left, right, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
}
