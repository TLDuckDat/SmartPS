using System.Diagnostics.CodeAnalysis;

namespace SmartPS.Web.Application.Common.Results;

/// <summary>Kết quả của use case không có giá trị trả về: thành công hoặc một <see cref="Results.Error"/>.</summary>
public class Result
{
    protected Result(Error? error)
    {
        Error = error;
    }

    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static Result Success() => new(null);

    public static Result<T> Success<T>(T value) => Result<T>.FromValue(value);

    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

#pragma warning disable CA2225 // Có sẵn Result.Failure(error) làm phương án thay thế tường minh.
    public static implicit operator Result(Error error) => Failure(error);
#pragma warning restore CA2225
}

/// <summary>Kết quả có giá trị: đọc <see cref="Value"/> chỉ khi <see cref="Result.IsSuccess"/>.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value)
        : base(null)
    {
        _value = value;
    }

    private Result(Error error)
        : base(error)
    {
    }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"Result has no value: {Error.Code}.");

    internal static Result<T> FromValue(T value) => new(value);

    internal static Result<T> FromError(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(error);
    }

#pragma warning disable CA2225 // Toán tử chuyển đổi ngầm là cách dùng chủ đích: "return value;" hoặc "return error;" trong handler.
    public static implicit operator Result<T>(T value) => FromValue(value);

    public static implicit operator Result<T>(Error error) => FromError(error);
#pragma warning restore CA2225
}
