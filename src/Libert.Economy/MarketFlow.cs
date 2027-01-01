using Libert.Core.Identity;

namespace Libert.Economy;

/// <summary>
/// A complete, comparable set of production and consumption observed since the
/// previous market update. A partial restore must set <see cref="IsComplete"/>
/// to false; the persistent market service refuses that update.
/// </summary>
public sealed record MarketFlow(
    IReadOnlyDictionary<ContentId, long> Produced,
    IReadOnlyDictionary<ContentId, long> Consumed,
    bool IsComplete);
