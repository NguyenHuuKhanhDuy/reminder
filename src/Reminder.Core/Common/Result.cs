namespace Reminder.Core.Common;

public enum ErrorCode { Failed, Unsupported, Validation, NotFound }

public sealed record Error(ErrorCode Code, string Message);

/// <summary>Expected failures are values, not exceptions.</summary>
public class Result
{
    protected Result(Error? error) { Error = error; }
    public Error? Error { get; }
    public bool IsSuccess => Error is null;
    public static Result Ok() => new(null);
    public static Result Fail(ErrorCode code, string message) => new(new Error(code, message));
}

public sealed class Result<T> : Result
{
    private Result(T? value, Error? error) : base(error) { Value = value; }
    public T? Value { get; }
    public static Result<T> Ok(T value) => new(value, null);
    public new static Result<T> Fail(ErrorCode code, string message) => new(default, new Error(code, message));
}
