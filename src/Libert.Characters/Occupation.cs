using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>
/// Job currently held by a character: one content id of the job kind.
/// Which jobs exist, what they produce and their labels belong to the
/// content system (ARCH-001 §11); the assignment rules live in
/// <see cref="Jobs"/>. A character with no component holds no job.
/// </summary>
public sealed record Occupation(ContentId Job) : IEntityComponent;
