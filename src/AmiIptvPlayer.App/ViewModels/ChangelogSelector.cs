namespace AmiIptvPlayer.App.ViewModels;

// Selección de novedades según la versión en ejecución: la
// carpeta changelog/ del repo lleva un archivo por versión
// (1.0.2.md, …) embebido en la app, sin red. Una release X.Y.Z
// muestra solo su archivo; un build de desarrollo
// (1.0.0-build.{hash}) muestra el archivo más reciente incluido,
// porque ese build ya lleva los cambios de la próxima versión
// respecto a la anterior publicada. Sin archivo para la versión,
// la página enseña un texto neutro.
public static class ChangelogSelector
{
    public const string NoNewsText = "No hay novedades registradas para esta versión.";

    public static (string Version, string Markdown)? Select(
        string runningVersion,
        IReadOnlyDictionary<string, string> filesByVersion)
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
                ? (version, markdown)
                : null;
        }

        string? latest = filesByVersion.Keys
            .Where(candidate => ParseVersion(candidate) is not null)
            .OrderByDescending(candidate => ParseVersion(candidate))
            .FirstOrDefault();
        return latest is null ? null : (latest, filesByVersion[latest]);
    }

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
        if (runningVersion.Contains('-', StringComparison.Ordinal))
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
    // última leída guardada en local. Se compara la versión de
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
