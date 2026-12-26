namespace Libert.Content;

/// <summary>
/// The declared origin of a content definition. The source is a reference chosen
/// by the content author; the loader validates its presence, not its truth.
/// </summary>
public sealed record ContentProvenance(
    ContentProvenanceKind Kind,
    string Source);
