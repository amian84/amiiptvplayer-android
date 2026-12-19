using System.Reflection;

namespace AmiIptvPlayer.App.Services;

// Archivos changelog/<versión>.md del repo, embebidos en el
// ensamblado de la app al compilar (EmbeddedResource en el
// csproj, sin el README de la carpeta): «Novedades» funciona sin
// red y siempre enseña lo que lleva este build.
public static class EmbeddedChangelog
{
    private const string ResourcePrefix = "changelog/";

    public static IReadOnlyDictionary<string, string> Read()
    {
        Assembly assembly = typeof(EmbeddedChangelog).Assembly;
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                || !resourceName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string version = resourceName[ResourcePrefix.Length..^3];
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                continue;
            }

            using var reader = new StreamReader(stream);
            files[version] = reader.ReadToEnd();
        }

        return files;
    }
}
