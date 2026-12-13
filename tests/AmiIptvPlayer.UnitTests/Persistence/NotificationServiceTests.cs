using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Infrastructure.Persistence;
using AwesomeAssertions;
using Xunit;

namespace AmiIptvPlayer.UnitTests.Persistence;

// Registro de notificaciones internas (pauta 73): persistente, las más
// recientes primero, con límite y borrable; solo dentro de la app.
public sealed class NotificationServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AmiIptvPlayerTests", Guid.NewGuid().ToString("N"));
    private readonly FixedTimeProvider _timeProvider = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private NotificationService CreateService() =>
        new(
            new JsonFileStore<List<AppNotification>>(Path.Combine(_directory, "notifications.json")),
            _timeProvider);

    [Fact]
    public async Task Should_KeepNewestFirst_When_NotificationsAreAdded()
    {
        NotificationService service = CreateService();

        service.Notify(NotificationLevel.Info, "Iniciando la carga de la EPG…");
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        service.Notify(NotificationLevel.Success, "Carga de la EPG finalizada con éxito.");
        await service.LoadAsync(CancellationToken.None);

        service.Notifications.Select(notification => notification.Message).Should().Equal(
            "Carga de la EPG finalizada con éxito.",
            "Iniciando la carga de la EPG…");
        service.UnreadCount.Should().Be(2);
    }

    [Fact]
    public async Task Should_PersistNotifications_When_ServiceIsRecreated()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Error, "No se pudo cargar la lista.");
        await service.LoadAsync(CancellationToken.None);

        NotificationService recreated = CreateService();
        await recreated.LoadAsync(CancellationToken.None);

        recreated.Notifications.Should().ContainSingle()
            .Which.Message.Should().Be("No se pudo cargar la lista.");
        recreated.UnreadCount.Should().Be(1);
    }

    [Fact]
    public async Task Should_MarkAllRead_When_MarkAllReadIsInvoked()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Uno.");
        service.Notify(NotificationLevel.Info, "Dos.");
        await service.LoadAsync(CancellationToken.None);

        await service.MarkAllReadAsync(CancellationToken.None);

        service.UnreadCount.Should().Be(0);
        service.Notifications.Should().OnlyContain(notification => notification.IsRead);
    }

    [Fact]
    public async Task Should_RemoveNotification_When_ItIsDismissed()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Se queda.");
        service.Notify(NotificationLevel.Info, "Se borra.");
        await service.LoadAsync(CancellationToken.None);
        Guid dismissedId = service.Notifications[0].Id;

        await service.DismissAsync(dismissedId, CancellationToken.None);

        service.Notifications.Should().ContainSingle()
            .Which.Message.Should().Be("Se queda.");
    }

    [Fact]
    public async Task Should_RemoveAll_When_ClearAllIsInvoked()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Uno.");
        await service.LoadAsync(CancellationToken.None);

        await service.ClearAllAsync(CancellationToken.None);

        service.Notifications.Should().BeEmpty();
        service.UnreadCount.Should().Be(0);
    }

    [Fact]
    public async Task Should_DropOldest_When_LimitIsExceeded()
    {
        NotificationService service = CreateService();
        for (int i = 0; i < NotificationService.MaxNotifications + 5; i++)
        {
            service.Notify(NotificationLevel.Info, $"Notificación {i}.");
        }

        await service.LoadAsync(CancellationToken.None);

        service.Notifications.Should().HaveCount(NotificationService.MaxNotifications);
        service.Notifications[0].Message.Should().Be($"Notificación {NotificationService.MaxNotifications + 4}.");
        service.Notifications[^1].Message.Should().Be("Notificación 5.");
    }

    [Fact]
    public async Task Should_RaiseChanged_When_NotificationIsAdded()
    {
        NotificationService service = CreateService();
        int changes = 0;
        service.Changed += (_, _) => changes++;

        service.Notify(NotificationLevel.Info, "Hola.");
        await service.LoadAsync(CancellationToken.None);

        changes.Should().Be(2); // Notify + LoadAsync (barrera de la cola)
        service.Notifications.Should().ContainSingle();
    }


    [Fact]
    public async Task Should_UseInjectedId_When_NotificationIsAdded()
    {
        var expectedId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var service = new NotificationService(
            new JsonFileStore<List<AppNotification>>(Path.Combine(_directory, "notifications.json")),
            _timeProvider,
            () => expectedId);

        service.Notify(NotificationLevel.Info, "Hola.");
        await service.LoadAsync(CancellationToken.None);

        service.Notifications.Should().ContainSingle().Which.Id.Should().Be(expectedId);
    }

    // Un suscriptor de Changed que lanza no rompe la cola ni hace
    // que las operaciones lancen.
    [Fact]
    public async Task Should_NotThrow_When_ChangedSubscriberThrows()
    {
        NotificationService service = CreateService();
        service.Changed += (_, _) => throw new InvalidOperationException("boom");

        service.Notify(NotificationLevel.Info, "Hola.");
        await service.LoadAsync(CancellationToken.None);
        await service.MarkAllReadAsync(CancellationToken.None);

        service.Notifications.Should().ContainSingle();
        service.UnreadCount.Should().Be(0);
    }

    [Fact]
    public async Task Should_NotDismiss_When_TokenIsAlreadyCancelled()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Hola.");
        await service.LoadAsync(CancellationToken.None);
        Guid id = service.Notifications[0].Id;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Func<Task> act = () => service.DismissAsync(id, cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        service.Notifications.Should().ContainSingle();
    }

    // Entradas nulas de un JSON con forma corrupta se descartan.
    [Fact]
    public async Task Should_SkipNullEntries_When_StoredJsonHasNulls()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(
            Path.Combine(_directory, "notifications.json"),
            """[null,{"Id":"11111111-2222-3333-4444-555555555555","Timestamp":"2026-12-13T15:00:00+01:00","Level":"Info","Message":"Hola.","IsRead":false}]""",
            TestContext.Current.CancellationToken);
        NotificationService service = CreateService();

        await service.LoadAsync(CancellationToken.None);

        service.Notifications.Should().ContainSingle().Which.Message.Should().Be("Hola.");
    }

    // Vida de 2 días: a las 48 h exactas vive, pasadas se autoborra
    // al listar y al contar.
    [Fact]
    public async Task Should_PruneExpired_When_ListingAfterTwoDays()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Caduca.");
        await service.LoadAsync(CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromDays(2));
        service.Notifications.Should().ContainSingle();

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        service.Notifications.Should().BeEmpty();
        service.UnreadCount.Should().Be(0);
    }

    // Al cargar, las caducadas del fichero se quitan y el fichero
    // queda actualizado sin ellas.
    [Fact]
    public async Task Should_PruneExpiredAndPersist_When_LoadingStoredNotifications()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Vieja.");
        await service.LoadAsync(CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromDays(2) + TimeSpan.FromHours(1));
        NotificationService recreated = CreateService();
        await recreated.LoadAsync(CancellationToken.None);

        recreated.Notifications.Should().BeEmpty();
        string stored = await File.ReadAllTextAsync(
            Path.Combine(_directory, "notifications.json"),
            TestContext.Current.CancellationToken);
        stored.Should().NotContain("Vieja.");
    }

    // Al apuntar una nueva también caen las caducadas.
    [Fact]
    public async Task Should_PruneExpired_When_NotifyingNewOne()
    {
        NotificationService service = CreateService();
        service.Notify(NotificationLevel.Info, "Vieja.");
        await service.LoadAsync(CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromDays(3));
        service.Notify(NotificationLevel.Success, "Nueva.");
        await service.LoadAsync(CancellationToken.None);

        service.Notifications.Should().ContainSingle()
            .Which.Message.Should().Be("Nueva.");
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 13, 15, 0, 0, TimeSpan.FromHours(1));

        public override DateTimeOffset GetUtcNow() => _now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public void Advance(TimeSpan amount) => _now += amount;
    }
}
