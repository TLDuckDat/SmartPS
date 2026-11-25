namespace SmartPS.Web.Application.Common.Results;

/// <summary>Loại lỗi nghiệp vụ; tầng API ánh xạ sang mã HTTP (CONVENTIONS.md §2.3).</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    Forbidden,
    Locked,
    Unexpected,
}

/// <summary>
/// Lỗi trả về từ use case. <see cref="Code"/> ổn định (vd "Auth.InvalidCredentials") để frontend tra chuỗi i18n;
/// <see cref="Message"/> là câu tiếng Anh trung lập, không chứa dữ liệu nhạy cảm.
/// </summary>
public sealed record Error(
    string Code,
    string Message,
    ErrorType Type,
    IReadOnlyDictionary<string, string[]>? Fields = null)
{
    /// <summary>Thông điệp nghiệp vụ đã bản địa hoá từ service lõi – hiển thị nguyên văn cho nhân viên (không chứa dữ liệu nhạy cảm).</summary>
    public string? Detail { get; init; }

    public static Error Validation(string code, string message, IReadOnlyDictionary<string, string[]>? fields = null)
        => new(code, message, ErrorType.Validation, fields);

    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static Error Unauthorized(string code, string message) => new(code, message, ErrorType.Unauthorized);

    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    public static Error Locked(string code, string message) => new(code, message, ErrorType.Locked);
}
