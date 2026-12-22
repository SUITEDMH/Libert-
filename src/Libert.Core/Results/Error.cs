namespace Libert.Core.Results;

public enum ErrorSeverity
{
    Information,
    Warning,
    Error,
    Critical
}

public sealed record Error(
    string Code,
    string Message,
    ErrorSeverity Severity)
{
    /// <summary>
    /// Text for logs, such as an exception with its type and call stack.
    /// It is not meant to be shown to players.
    /// </summary>
    public string? Details { get; init; }

    /// <summary>Describes an unexpected exception without losing its origin.</summary>
    public static Error FromException(
        string code, string message, ErrorSeverity severity, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new Error(code, $"{message}: {exception.Message}", severity)
        {
            Details = exception.ToString()
        };
    }

    /// <summary>Gathers several errors into one, with the code and message of each.</summary>
    public static Error Combine(
        string code, string message, ErrorSeverity severity, params IReadOnlyList<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var details = errors.Where(error => error.Details is not null)
            .Select(error => $"[{error.Code}] {error.Details}")
            .ToArray();

        return new Error(code,
            $"{message}: {string.Join(" ", errors.Select(error => $"[{error.Code}] {error.Message}"))}",
            severity)
        {
            Details = details.Length == 0 ? null : string.Join(Environment.NewLine, details)
        };
    }
}
