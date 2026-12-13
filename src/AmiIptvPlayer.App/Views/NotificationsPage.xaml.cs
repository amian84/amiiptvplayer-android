using AmiIptvPlayer.App.Services;
using AmiIptvPlayer.App.ViewModels;
using AmiIptvPlayer.Application.Ports;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.App.Views;

// Sección «Notificaciones» (pauta 73): registro interno de la app,
// solo dentro de la app. Al aparecer se carga y se marca todo como
// leído; mientras está en pantalla, un cambio del registro (p. ej.
// termina un refresco en segundo plano) actualiza la lista sola.
public sealed partial class NotificationsPage : ContentPage
{
    private readonly NotificationsViewModel _viewModel;
    private readonly INotificationService _notificationService;
    private readonly ILogger<NotificationsPage> _logger;
    private bool _subscribed;

    public NotificationsPage(
        NotificationsViewModel viewModel,
        INotificationService notificationService,
        ILogger<NotificationsPage> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(logger);
        InitializeComponent();
        _viewModel = viewModel;
        _notificationService = notificationService;
        _logger = logger;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_subscribed)
        {
            _notificationService.Changed += OnNotificationsChanged;
            _subscribed = true;
        }

        _viewModel.IsBusy = true;
        _ = SafeFireAndForget.RunAsync(
            _viewModel.LoadCommand.ExecuteAsync(null),
            _logger);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_subscribed)
        {
            _notificationService.Changed -= OnNotificationsChanged;
            _subscribed = false;
        }
    }

    // El cambio puede llegar desde un hilo en segundo plano (un
    // refresco que termina): la lista se reconstruye en el hilo de UI.
    private void OnNotificationsChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(_viewModel.Refresh);
}
