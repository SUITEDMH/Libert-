using System.Numerics;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Exact rational arithmetic for decimal inputs. Decimal multiplication can
/// round a repeating quotient back to an integer, so conversions must not rely
/// on decimal equality alone.
/// </summary>
internal sealed class ExactRational
{
    private const string NotRepresentable = "world.coordinate_not_representable";
    private const string Overflow = "world.coordinate_overflow";
    private static readonly BigInteger DecimalMaxMantissa =
        (BigInteger.One << 96) - BigInteger.One;

    private ExactRational(BigInteger numerator, BigInteger denominator)
    {
        Numerator = numerator;
        Denominator = denominator;
    }

    public BigInteger Numerator { get; }
    public BigInteger Denominator { get; }

    public static ExactRational FromDecimal(decimal value)
    {
        var bits = decimal.GetBits(value);
        var mantissa = ((BigInteger)(uint)bits[2] << 64)
            | ((BigInteger)(uint)bits[1] << 32)
            | (BigInteger)(uint)bits[0];
        if (bits[3] < 0)
            mantissa = -mantissa;

        var scale = (bits[3] >> 16) & 0x7F;
        return Normalize(mantissa, BigInteger.Pow(10, scale));
    }

    public static ExactRational FromInt64(long value)
        => Normalize(value, BigInteger.One);

    public ExactRational Multiply(ExactRational other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Normalize(
            Numerator * other.Numerator,
            Denominator * other.Denominator);
    }

    public ExactRational Divide(ExactRational other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.Numerator.IsZero)
            throw new DivideByZeroException();

        return Normalize(
            Numerator * other.Denominator,
            Denominator * other.Numerator);
    }

    /// <summary>Converts an exact integer rational to Int64 or refuses it.</summary>
    public Result<long> ToInt64()
    {
        if (Denominator != BigInteger.One)
        {
            return Failure<long>(NotRepresentable,
                "The coordinate is not an exact integer.");
        }

        if (Numerator < (BigInteger)long.MinValue
            || Numerator > (BigInteger)long.MaxValue)
        {
            return Failure<long>(Overflow,
                "The world coordinate is outside the Int64 range.");
        }

        return Result<long>.Success((long)Numerator);
    }

    /// <summary>Converts a rational to decimal only when its representation is exact.</summary>
    public Result<decimal> ToDecimal()
    {
        // Decimal's largest finite value has a 96-bit mantissa at scale zero.
        if (BigInteger.Abs(Numerator) > DecimalMaxMantissa * Denominator)
        {
            return Failure<decimal>(Overflow,
                "The local coordinate exceeds the decimal range.");
        }

        var denominator = Denominator;
        var twos = 0;
        var fives = 0;
        while (denominator.IsEven)
        {
            denominator /= 2;
            twos++;
        }
        while (denominator % 5 == 0)
        {
            denominator /= 5;
            fives++;
        }

        // A reduced denominator with any other prime factor is a repeating
        // decimal and cannot be represented exactly by System.Decimal.
        if (!denominator.IsOne)
        {
            return Failure<decimal>(NotRepresentable,
                "The local coordinate has a repeating decimal expansion.");
        }

        var scale = Math.Max(twos, fives);
        if (scale > 28)
        {
            return Failure<decimal>(NotRepresentable,
                "The local coordinate needs more than 28 decimal places.");
        }

        var numerator = Numerator;
        if (scale > twos)
            numerator *= BigInteger.Pow(2, scale - twos);
        if (scale > fives)
            numerator *= BigInteger.Pow(5, scale - fives);
        if (BigInteger.Abs(numerator) > DecimalMaxMantissa)
        {
            return Failure<decimal>(NotRepresentable,
                "The local coordinate exceeds the decimal mantissa.");
        }

        var negative = numerator.Sign < 0;
        var magnitude = BigInteger.Abs(numerator);
        var mask = new BigInteger(uint.MaxValue);
        var low = (int)(uint)(magnitude & mask);
        var middle = (int)(uint)((magnitude >> 32) & mask);
        var high = (int)(uint)((magnitude >> 64) & mask);

        return Result<decimal>.Success(
            new decimal(low, middle, high, negative, (byte)scale));
    }

    private static ExactRational Normalize(
        BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero)
            throw new ArgumentOutOfRangeException(nameof(denominator));
        if (denominator.Sign < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }
        if (numerator.IsZero)
            return new ExactRational(BigInteger.Zero, BigInteger.One);

        var divisor = BigInteger.GreatestCommonDivisor(
            BigInteger.Abs(numerator), denominator);
        return new ExactRational(numerator / divisor, denominator / divisor);
    }

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
