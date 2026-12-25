using System.Collections.Immutable;

namespace Libert.Content;

/// <summary>
/// Metadata carried by one content definition. Labels are keyed by locale and
/// remain separate from the stable content id and from runtime state.
/// </summary>
public sealed record ContentMetadata(
    int Version,
    ContentStatus Status,
    ContentProvenance Provenance,
    ImmutableDictionary<string, string> Labels);
