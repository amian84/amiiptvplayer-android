using AmiIptvPlayer.Domain.Errors;

namespace AmiIptvPlayer.Domain.Results;

public sealed class Result<T> : Result
{
    internal Result(bool isSuccess, T? value, DomainError? error)
        : base(isSuccess, error)
    {
        Value = value;
    }

    public T? Value { get; }
}
