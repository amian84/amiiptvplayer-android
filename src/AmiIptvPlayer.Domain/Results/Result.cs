using AmiIptvPlayer.Domain.Errors;

namespace AmiIptvPlayer.Domain.Results;

public class Result
{
    protected Result(bool isSuccess, DomainError? error)
    {
        IsSuccess = isSuccess;
        DomainError = error;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public DomainError? DomainError { get; }

    public static Result Success() => new(true, null);

    public static Result Failure(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(false, error);
    }

    public static Result<T> Success<T>(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Result<T>(true, value, null);
    }

    public static Result<T> Failure<T>(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(false, default, error);
    }
}
