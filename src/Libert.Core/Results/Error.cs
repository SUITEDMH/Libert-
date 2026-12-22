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
    ErrorSeverity Severity);
