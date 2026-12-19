using AmiIptvPlayer.Application.Ports;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmiIptvPlayer.App.ViewModels;

// «Novedades» del menú lateral: solo los cambios de la versión
// que se está ejecutando respecto a la anterior, leídos de los
// archivos changelog/<versión>.md embebidos en la app (sin red).
// Qué archivo toca lo decide ChangelogSelector.
public sealed partial class ChangelogViewModel : ObservableObject
{
    private readonly IAppSettingsStore? _appSettingsStore;

    public ChangelogViewModel(
        string runningVersion,
        IReadOnlyDictionary<string, string> filesByVersion,
        IAppSettingsStore? appSettingsStore = null,
        string? publishedVersion = null)
    {
        _appSettingsStore = appSettingsStore;
        ArgumentNullException.ThrowIfNull(filesByVersion);
        RunningVersion = string.IsNullOrWhiteSpace(runningVersion)
            ? string.Empty
            : runningVersion.Trim();
        (string Version, string Markdown)? selected =
            ChangelogSelector.Select(RunningVersion, filesByVersion, publishedVersion);
        if (selected is { } news)
        {
            ChangelogVersion = news.Version;
            Title = ChangelogSelector.TitleFor(RunningVersion, news.Version, filesByVersion);
            Body = ChangelogSelector.ToDisplayText(news.Markdown);
        }
        else
        {
            Title = "Novedades";
            Body = ChangelogSelector.NoNewsText;
        }
    }

    public string RunningVersion { get; }

    // Versión de novedades que enseña este build (null si no hay
    // archivo): es la que se guarda como leída y la que decide el
    // puntito rojo del menú.
    public string? ChangelogVersion { get; }

    // El puntito rojo del menú cambió (leídas o nueva versión):
    // AppShell lo escucha para repintar el título del menú.
    public event EventHandler? UnreadStateChanged;

    [ObservableProperty]
    private bool _hasUnreadNews;

    // Lee la última versión de novedades leída y decide el
    // puntito. Lo llama AppShell al arrancar y la página al
    // abrirse (antes de marcar leídas).
    public async Task RefreshUnreadStateAsync(CancellationToken cancellationToken = default)
    {
        string? lastRead = _appSettingsStore is null
            ? null
            : await _appSettingsStore.GetLastReadChangelogVersionAsync(cancellationToken);
        bool unread = ChangelogSelector.IsUnread(ChangelogVersion, lastRead);
        if (unread != HasUnreadNews)
        {
            HasUnreadNews = unread;
            UnreadStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // Al abrir «Novedades» quedan leídas: se guarda la versión y
    // el puntito se apaga hasta la siguiente versión nueva.
    public async Task MarkReadAsync(CancellationToken cancellationToken = default)
    {
        if (ChangelogVersion is null)
        {
            return;
        }

        if (_appSettingsStore is not null)
        {
            await _appSettingsStore.SaveLastReadChangelogVersionAsync(
                ChangelogVersion,
                cancellationToken);
        }

        if (HasUnreadNews)
        {
            HasUnreadNews = false;
            UnreadStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [ObservableProperty]
    private string _title = "Novedades";

    [ObservableProperty]
    private string _body = ChangelogSelector.NoNewsText;
}
