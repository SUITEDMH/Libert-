namespace Libert.Core.Results;

public enum ResultState : byte
{
    Invalid = 0,
    Success = 1,
    Failure = 2
}

public readonly struct Result
{
    public ResultState State { get; }
    public bool IsSuccess => State == ResultState.Success;
    public bool IsFailure => State == ResultState.Failure;
    public Error? Error { get; }

    private Result(ResultState state, Error? error)
        => (State, Error) = (state, error);

    public static Result Success() => new(ResultState.Success, null);

    public static Result Failure(Error error)
        => new(ResultState.Failure,
            error ?? throw new ArgumentNullException(nameof(error)));
}

public readonly struct Result<T>
{
    private readonly T? _value;

    public ResultState State { get; }
    public bool IsSuccess => State == ResultState.Success;
    public bool IsFailure => State == ResultState.Failure;
    public Error? Error { get; }

    private Result(ResultState state, T? value, Error? error)
        => (State, _value, Error) = (state, value, error);

    public static Result<T> Success(T value)
        => new(ResultState.Success, value, null);

    public static Result<T> Failure(Error error)
        => new(ResultState.Failure, default,
            error ?? throw new ArgumentNullException(nameof(error)));

    public T Value =>
        IsSuccess
            ? _value!
            : throw new InvalidOperationException(
                "A failed or invalid result has no value.");

    public bool TryGetValue(
        [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        value = _value!;
        return IsSuccess;
    }
}
