using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Models;
using AwesomeAssertions;
using NSubstitute;
using Xunit;

namespace AmiIptvPlayer.UnitTests.ViewModels;

// Sección «Notificaciones» (pauta 73): registro interno con hora,
// borrable desplazando cada entrada y marcado como leído al abrir.
public sealed class NotificationsViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 15, 30, 0, TimeSpan.FromHours(1));

    private readonly INotificationService _notificationService = Substitute.For<INotificationService>();
    private readonly List<AppNotification> _stored =
    [
        new(Guid.NewGuid(), Now.AddMinutes(-5), NotificationLevel.Success, "Carga de la EPG finalizada con éxito.", IsRead: false),
        new(Guid.NewGuid(), Now.AddDays(-1), NotificationLevel.Error, "No se pudo cargar la lista.", IsRead: true),
    ];

    private NotificationsViewModel CreateViewModel()
    {
        _notificationService.Notifications.Returns(_ => _stored.ToList());
        return new NotificationsViewModel(_notificationService, new FixedTimeProvider());
    }

    [Fact]
    public async Task Should_ShowNotificationsAndMarkRead_When_Loaded()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.HasNotifications.Should().BeTrue();
        viewModel.Items.Select(item => item.Message).Should().Equal(
            "Carga de la EPG finalizada con éxito.",
            "No se pudo cargar la lista.");
        viewModel.Items[0].IsUnread.Should().BeTrue();
        viewModel.Items[1].IsUnread.Should().BeFalse();
        await _notificationService.Received(1).MarkAllReadAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ShowDateAndTime_When_Loaded()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Items[0].TimeText.Should().Contain("/").And.Contain(":");
        viewModel.Items[1].TimeText.Should().Contain("/").And.Contain(":");
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ReverseOrder_When_SortOrderIsToggled()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Items[0].Message.Should().Be("Carga de la EPG finalizada con éxito.");

        viewModel.ToggleSortOrderCommand.Execute(null);

        viewModel.Items[0].Message.Should().Be("No se pudo cargar la lista.");
        viewModel.SortOrderText.Should().Be("Más antiguas primero");

        viewModel.ToggleSortOrderCommand.Execute(null);

        viewModel.Items[0].Message.Should().Be("Carga de la EPG finalizada con éxito.");
        viewModel.SortOrderText.Should().Be("Más recientes primero");
    }

    [Fact]
    public async Task Should_DismissNotification_When_Swiped()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);
        NotificationItemViewModel dismissed = viewModel.Items[0];
        _notificationService
            .When(service => service.DismissAsync(dismissed.Notification.Id, Arg.Any<CancellationToken>()))
            .Do(_ => _stored.RemoveAll(notification => notification.Id == dismissed.Notification.Id));

        await viewModel.DismissCommand.ExecuteAsync(dismissed);

        await _notificationService.Received(1)
            .DismissAsync(dismissed.Notification.Id, Arg.Any<CancellationToken>());
        viewModel.Items.Should().ContainSingle()
            .Which.Message.Should().Be("No se pudo cargar la lista.");
    }

    [Fact]
    public async Task Should_ClearAll_When_ClearAllIsInvoked()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);
        _notificationService
            .When(service => service.ClearAllAsync(Arg.Any<CancellationToken>()))
            .Do(_ => _stored.Clear());

        await viewModel.ClearAllCommand.ExecuteAsync(null);

        viewModel.Items.Should().BeEmpty();
        viewModel.HasNotifications.Should().BeFalse();
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    // Al abrir la sección se marca todo como leído y la página
    // reconstruye la lista con cada cambio del servicio: la negrita
    // de lo que llegó sin leer se conserva igualmente.
    [Fact]
    public async Task Should_KeepUnreadMarkAfterRefresh_When_LoadMarksAllRead()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        _notificationService
            .When(service => service.MarkAllReadAsync(Arg.Any<CancellationToken>()))
            .Do(_ =>
            {
                for (int i = 0; i < _stored.Count; i++)
                {
                    _stored[i] = _stored[i] with { IsRead = true };
                }
            });

        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Refresh();

        viewModel.Items[0].IsUnread.Should().BeTrue();
        viewModel.Items[1].IsUnread.Should().BeFalse();
    }

    [Fact]
    public async Task Should_ShowSpanishError_When_LoadFails()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        _notificationService
            .LoadAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("boom")));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("No se pudieron cargar las notificaciones.");
        viewModel.HasStatusMessage.Should().BeTrue();
    }

    [Fact]
    public async Task Should_ShowSpanishError_When_DismissFails()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);
        NotificationItemViewModel item = viewModel.Items[0];
        _notificationService
            .DismissAsync(item.Notification.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("boom")));

        await viewModel.DismissCommand.ExecuteAsync(item);

        viewModel.StatusMessage.Should().Be("No se pudo borrar la notificación.");
        viewModel.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Should_ShowSpanishError_When_ClearAllFails()
    {
        NotificationsViewModel viewModel = CreateViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);
        _notificationService
            .ClearAllAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("boom")));

        await viewModel.ClearAllCommand.ExecuteAsync(null);

        viewModel.StatusMessage.Should().Be("No se pudieron borrar las notificaciones.");
        viewModel.Items.Should().HaveCount(2);
    }
}
