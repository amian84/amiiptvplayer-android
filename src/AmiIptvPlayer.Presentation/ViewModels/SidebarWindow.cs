namespace AmiIptvPlayer.App.ViewModels;

// Ventana y grupos de la barra lateral del reproductor
// (pauta 51): lógica pura de paginación (solo objetos visibles,
// pauta 70) y de las flechas de grupo de arriba, que ciclan la
// lista con «Todos» primero y por defecto.
public static class SidebarWindow
{
    // Grupo siguiente/anterior con las flechas: cicla por los
    // extremos y un grupo que ya no existe vuelve a «Todos» (el
    // primero), que es el defecto de la barra.
    public static string CycleGroup(IReadOnlyList<string> groups, string current, int delta)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (groups.Count == 0)
        {
            return current;
        }

        int index = -1;
        for (int i = 0; i < groups.Count; i++)
        {
            if (string.Equals(groups[i], current, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return groups[0];
        }

        int next = ((index + delta) % groups.Count + groups.Count) % groups.Count;
        return groups[next];
    }

    // Quedan elementos por cargar en la ventana al hacer scroll.
    public static bool HasMore(int total, int loaded) => loaded < total;

    // Skip de la siguiente ventana: lo ya cargado, sin pasar del
    // total.
    public static int NextSkip(int total, int loaded) => Math.Min(loaded, Math.Max(total, 0));
}
