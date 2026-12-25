using Libert.Core.Entities;

namespace Libert.World;

/// <summary>Season of the world clock, four steps a cycle.</summary>
public enum Season : byte
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3,
}

/// <summary>Weather drawn for a day: the base set the era rules extend.</summary>
public enum WeatherKind : byte
{
    Clear = 0,
    Rain = 1,
    Storm = 2,
}

/// <summary>
/// Season and weather carried by the world's climate entity. The season
/// follows the simulated clock and the era's days-per-season rule; the
/// weather is drawn by the weather system. Views read it, systems write
/// it (ARCH-001 §7).
/// </summary>
public sealed record Climate(Season Season, WeatherKind Weather)
    : IEntityComponent;
