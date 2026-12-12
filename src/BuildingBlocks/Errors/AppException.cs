using Microsoft.AspNetCore.Http;

namespace RailBook.BuildingBlocks.Errors;

/// <summary>
/// An expected, client-facing failure (validation, not found, conflict...).
/// <paramref name="code"/> is a stable machine-readable identifier the UI can switch on.
/// </summary>
public class AppException(int statusCode, string code, string title, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public string Title { get; } = title;

    public static AppException NotFound(string code, string message) =>
        new(StatusCodes.Status404NotFound, code, "Not found", message);

    public static AppException Conflict(string code, string message) =>
        new(StatusCodes.Status409Conflict, code, "Conflict", message);

    public static AppException Validation(string code, string message) =>
        new(StatusCodes.Status400BadRequest, code, "Invalid request", message);

    public static AppException Unauthorized(string code, string message) =>
        new(StatusCodes.Status401Unauthorized, code, "Unauthorized", message);

    public static AppException Forbidden(string code, string message) =>
        new(StatusCodes.Status403Forbidden, code, "Forbidden", message);
}
