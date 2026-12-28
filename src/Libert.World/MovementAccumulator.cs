namespace Libert.World;

/// <summary>
/// Accumulates continuous movement input until it represents a whole world cell.
/// The host remains responsible for collision checks and for applying the returned
/// adjacent cell; this type only owns the fractional arithmetic.
/// </summary>
public sealed class MovementAccumulator
{
    private double _x;
    private double _y;

    public (double X, double Y) Fraction => (_x, _y);

    public void Reset()
    {
        _x = 0;
        _y = 0;
    }

    /// <summary>
    /// Adds one frame of input. A null <see cref="MovementAdvance.Next"/> means
    /// that less than one whole cell has accumulated; the fraction is retained.
    /// A returned cell is adjacent even when a slow frame supplied more distance.
    /// </summary>
    public MovementAdvance Advance(
        WorldPosition position, int directionX, int directionY, double distance)
    {
        if (distance < 0 || double.IsNaN(distance) || double.IsInfinity(distance))
            throw new ArgumentOutOfRangeException(nameof(distance));

        if (directionX == 0 && directionY == 0)
        {
            Reset();
            return new MovementAdvance(null, Fraction);
        }

        var length = Math.Sqrt(
            (double)directionX * directionX + (double)directionY * directionY);
        _x += directionX / length * distance;
        _y += directionY / length * distance;

        var wholeX = (long)Math.Truncate(_x);
        var wholeY = (long)Math.Truncate(_y);
        if (wholeX == 0 && wholeY == 0)
            return new MovementAdvance(null, Fraction);

        var next = Steps.OneStepTowards(
            position, position.X + wholeX, position.Y + wholeY);
        _x -= next.X - position.X;
        _y -= next.Y - position.Y;
        return new MovementAdvance(next, Fraction);
    }
}

/// <summary>The adjacent cell requested by one frame, and the remaining fraction.</summary>
public sealed record MovementAdvance(
    WorldPosition? Next, (double X, double Y) Fraction);
