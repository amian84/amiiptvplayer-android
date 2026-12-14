using System.Text.RegularExpressions;
using AmiIptvPlayer.Application.Ports;
using AmiIptvPlayer.Domain.Errors;
using AmiIptvPlayer.Domain.Models;
using AmiIptvPlayer.Domain.Results;
using Microsoft.Extensions.Logging;

namespace AmiIptvPlayer.Application.Themes;

public sealed partial class ThemeService
{
    private readonly IThemeStore _store;
    private readonly IThemeApplier _applier;
    private readonly ILogger<ThemeService> _logger;

    public ThemeService(IThemeStore store, IThemeApplier applier, ILogger<ThemeService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(applier);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _applier = applier;
        _logger = logger;
    }

    public async Task<Result<ThemeChoice>> GetCurrentAsync(CancellationToken cancellationToken)
    {
        ThemeChoice? stored = await _store.GetAsync(cancellationToken);
        // Lo guardado también se valida: un JSON editado o corrupto
        // (hex inválido, preset desconocido) cae al tema por defecto
        // en vez de llegar tal cual al applier.
        return Result.Success(
            stored is not null && Validate(stored).IsSuccess
                ? stored
                : ThemeChoice.Default);
    }

    public async Task<Result<ThemeChoice>> ApplyAsync(ThemeChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);

        Result validation = Validate(choice);
        if (validation.IsFailure)
        {
            // Constraint: Result.Failure always carries a non-null DomainError; the compiler cannot prove it.
            return Result.Failure<ThemeChoice>(validation.DomainError!);
        }

        ThemeChoice normalized = choice.Preset is ThemePreset.Custom
            // Constraint: Validate proved CustomHex is a non-null valid hex colour for the Custom preset.
            ? choice with { CustomHex = choice.CustomHex!.ToUpperInvariant() }
            : choice with { CustomHex = null };

        await _store.SaveAsync(normalized, cancellationToken);
        await _applier.ApplyAsync(normalized, cancellationToken);
        LogThemeApplied(_logger, normalized.Preset, normalized.AccentHex);
        return Result.Success(normalized);
    }

    public Task<Result<ThemeChoice>> ResetAsync(CancellationToken cancellationToken) =>
        ApplyAsync(ThemeChoice.Default, cancellationToken);

    private static Result Validate(ThemeChoice choice)
    {
        if (!Enum.IsDefined(choice.Preset))
        {
            return Result.Failure(ThemeErrors.InvalidPreset);
        }

        if (choice.Preset is ThemePreset.Custom)
        {
            return IsValidHex(choice.CustomHex)
                ? Result.Success()
                : Result.Failure(ThemeErrors.InvalidHex(choice.CustomHex ?? string.Empty));
        }

        return Result.Success();
    }

    private static bool IsValidHex(string? value) =>
        value is not null && Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$");

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Theme applied: {Preset} {AccentHex}")]
    private static partial void LogThemeApplied(ILogger logger, ThemePreset preset, string accentHex);
}
