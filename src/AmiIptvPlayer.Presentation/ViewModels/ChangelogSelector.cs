namespace AmiIptvPlayer.App.ViewModels;

// Selección de novedades según la versión en ejecución: la
// carpeta changelog/ del repo lleva un archivo por versión
// (1.0.2.md, …) embebido en la app, sin red, y un marcador
// published.txt con la última versión publicada. Una release
// X.Y.Z muestra solo su archivo (toda la diferencia respecto a
// la anterior: la suma de las builds de por medio, que fueron
// acumulando sus cambios en ese archivo). Un build de
// desarrollo (1.0.0-build.{hash}) solo lleva novedades de sus
// cambios desde la última publicada: muestra el archivo más
// reciente solo si es mayor que la publicada; una build
// posterior a una release no repite cosas de esa release y, si
// aún no lleva cambios nuevos, no hay novedades (texto neutro
// y sin puntito). Sin archivo para la versión, texto neutro.
public static class ChangelogSelector
{
    public const string NoNewsText = "No hay novedades registradas para esta versión.";

    public static (string Version, string Markdown)? Select(
        string runningVersion,
        IReadOnlyDictionary<string, string> filesByVersion,
        string? publishedVersion = null)
    {
        ArgumentNullException.ThrowIfNull(filesByVersion);
        if (string.IsNullOrWhiteSpace(runningVersion) || filesByVersion.Count == 0)
        {
            return null;
        }

        string version = runningVersion.Trim();
        bool isDevelopmentBuild = version.Contains('-', StringComparison.Ordinal);
        if (!isDevelopmentBuild)
        {
            return filesByVersion.TryGetValue(version, out string? markdown)
                && HasNewsContent(markdown)
                ? (version, markdown)
                : null;
        }

        Version? published = publishedVersion is null
            ? null
            : ParseVersion(publishedVersion.Trim());
        string? latest = filesByVersion.Keys
            .Where(candidate => ParseVersion(candidate) is { } parsed
                && (published is null || parsed > published)
                && HasNewsContent(filesByVersion[candidate]))
            .OrderByDescending(candidate => ParseVersion(candidate))
            .FirstOrDefault();
        return latest is null ? null : (latest, filesByVersion[latest]);
    }

    // Un archivo solo con el título (próxima versión creada pero
    // aún sin cambios apuntados) no son novedades: ni texto ni
    // puntito.
    private static bool HasNewsContent(string markdown) =>
        ToDisplayText(markdown) != NoNewsText;

    // Título de «Novedades» según el tipo de versión en
    // ejecución: en una build (1.0.0-build.{hash}) es «Novedades
    // de la build X» con las novedades que lleva; en una release
    // limpia X.Y.Z es «Novedades de la versión X respecto a la
    // versión anterior Y», nombrando la anterior (la mayor
    // versión con archivo por debajo de la actual, o la inmediata
    // anterior si no hay archivo suyo, p. ej. 1.0.1 para la
    // 1.0.2).
    public static string TitleFor(
        string runningVersion,
        string changelogVersion,
        IReadOnlyDictionary<string, string> filesByVersion)
    {
        ArgumentNullException.ThrowIfNull(filesByVersion);
        // Sin versión en ejecución (null o en blanco) no es una
        // build: se titula como release con la de novedades, sin
        // reventar al buscar el guion.
        if (!string.IsNullOrWhiteSpace(runningVersion)
            && runningVersion.Contains('-', StringComparison.Ordinal))
        {
            return $"Novedades de la build {runningVersion.Trim()}";
        }

        string? previous = filesByVersion.Keys
            .Where(candidate => ParseVersion(candidate) is { } parsed
                && ParseVersion(changelogVersion) is { } current
                && parsed < current)
            .OrderByDescending(candidate => ParseVersion(candidate))
            .FirstOrDefault()
            ?? PreviousVersion(changelogVersion);
        return previous is null
            ? $"Novedades de la versión {changelogVersion} respecto a la versión anterior"
            : $"Novedades de la versión {changelogVersion} respecto a la versión anterior {previous}";
    }

    private static string? PreviousVersion(string version) =>
        ParseVersion(version) is { Build: > 0 } parsed
            ? $"{parsed.Major}.{parsed.Minor}.{parsed.Build - 1}"
            : null;

    // Puntito rojo de «Novedades» en el menú: hay novedades sin
    // leer si la versión de novedades de este build no es la
    // última leída guardada en local; en la primera instalación
    // (sin última leída) también sale, enseñando los cambios de
    // esa versión respecto a la anterior, la tuviera o no
    // instalada (decisión de David en la revisión de la PR #7). Se compara la versión de
    // novedades (la del archivo que se enseñaría), no el hash del
    // build: cada build de desarrollo de la misma próxima versión
    // no vuelve a encender el puntito, y la siguiente versión sí.
    public static bool IsUnread(string? changelogVersion, string? lastReadVersion) =>
        !string.IsNullOrWhiteSpace(changelogVersion)
        && !string.Equals(
            changelogVersion.Trim(),
            lastReadVersion?.Trim(),
            StringComparison.Ordinal);

    // Markdown sencillo del archivo a texto para la página:
    // fuera el título «# …», viñetas con «•» y el resto tal cual.
    public static string ToDisplayText(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var lines = new List<string>();
        foreach (string rawLine in markdown.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r').Trim();
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                lines.Add(line[3..].Trim());
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                lines.Add($"• {line[2..].Trim()}");
            }
            else if (line.Length > 0)
            {
                lines.Add(line);
            }
            else if (lines.Count > 0 && lines[^1].Length > 0)
            {
                lines.Add(string.Empty);
            }
        }

        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.Count == 0 ? NoNewsText : string.Join('\n', lines);
    }

    private static Version? ParseVersion(string candidate) =>
        Version.TryParse(candidate, out Version? version) ? version : null;
}
