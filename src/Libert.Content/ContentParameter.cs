using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// One named parameter of a content entry: a number or a text value, with
/// optional inclusive bounds checked at load time (ARCH-001 §11: values
/// out of range are detected by the validator). Numbers carry the bounds;
/// text values never do.
/// </summary>
public sealed record ContentParameter(
    decimal? Number,
    string? Text,
    decimal? Min,
    decimal? Max,
    bool IsNull = false)
{
    public bool IsNumber => Number is not null;

    /// <summary>The number value, or a failure when the parameter is text.</summary>
    public Result<decimal> AsNumber(string name)
    {
        if (Number is { } value)
            return Result<decimal>.Success(value);
        return Result<decimal>.Failure(new Error(
            "content.invalid_parameter",
            $"Paramètre '{name}' : valeur numérique absente.",
            ErrorSeverity.Error));
    }

    /// <summary>The text value, or a failure when the parameter is a number.</summary>
    public Result<string> AsText(string name)
    {
        if (Text is { } value)
            return Result<string>.Success(value);
        return Result<string>.Failure(new Error(
            "content.invalid_parameter",
            $"Paramètre '{name}' : valeur textuelle absente.",
            ErrorSeverity.Error));
    }
}
