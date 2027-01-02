using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// Loads and validates versioned JSON content documents (ARCH-001 §11,
/// docs/README versioning rules): a reader refuses a version higher than
/// the one it knows, duplicate ids, malformed ids, missing references,
/// dependency cycles, values outside their declared bounds and unknown
/// eras. Every refusal carries a stable `content.*` error code; nothing
/// is interpreted silently.
/// </summary>
public sealed class ContentCatalog
{
    /// <summary>Highest document format version this reader understands.</summary>
    public const int KnownFormatVersion = 1;

    // DateTimeOffset.TryParse alone accepts slash-separated dates and a space
    // before the time. The content contract is ISO 8601, so check the extended
    // ISO shape first and leave calendar/time validation to the invariant parser.
    private static readonly Regex IsoDateShape = new(
        @"^[0-9]{4}-[0-9]{2}-[0-9]{2}(?:T[0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\.[0-9]+)?)?(?:Z|[+-][0-9]{2}(?::?[0-9]{2})?)?)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(100));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        // A property written twice has two readings, and the last one wins in
        // silence. The editor already refuses such a document (JsonNode throws
        // on the duplicate), so the game must refuse it too, or the two
        // disagree about what a file means.
        AllowDuplicateProperties = false,
    };

    private readonly ImmutableDictionary<ContentId, ContentEntry> _entries;
    private readonly ImmutableArray<ContentId> _order;

    private ContentCatalog(
        int version,
        ImmutableDictionary<ContentId, ContentEntry> entries,
        ImmutableArray<ContentId> order,
        WorldContentDefinitions? worldContent = null)
    {
        Version = version;
        _entries = entries;
        _order = order;
        WorldContent = worldContent;
    }

    /// <summary>The document version this catalog was loaded from: the
    /// value entities are stamped with as their DefinitionVersion.</summary>
    public int Version { get; }

    public int Count => _order.Length;

    /// <summary>Every ordinary entry in document order.</summary>
    public ImmutableArray<ContentEntry> Entries =>
        [.. _order.Select(id => _entries[id])];

    /// <summary>Optional world definitions, or null for a legacy document.</summary>
    public WorldContentDefinitions? WorldContent { get; }

    /// <summary>
    /// Definition versions to stamp on runtime entities and saves. A declared
    /// metadata version wins; legacy entries use the document version, which is
    /// already the version stored on their runtime entities.
    /// </summary>
    public ImmutableDictionary<ContentId, int> DefinitionVersions
    {
        get
        {
            var versions = _entries.ToImmutableDictionary(
                pair => pair.Key,
                pair => pair.Value.Metadata?.Version ?? Version).ToBuilder();
            if (WorldContent is { } world)
            {
                foreach (var id in world.Scales.Select(definition => definition.Id)
                    .Concat(world.Zones.Select(definition => definition.Id))
                    .Concat(world.Regions.Select(definition => definition.Id))
                    .Concat(world.Resources.Select(definition => definition.Id))
                    .Concat(world.Families.Select(definition => definition.Id))
                    .Concat(world.Families.SelectMany(definition =>
                        definition.Members.Select(member => member.Id))))
                    versions[id] = Version;
            }
            return versions.ToImmutable();
        }
    }

    /// <summary>Validates a JSON document and builds the catalog.</summary>
    public static Result<ContentCatalog> Load(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            using var shapeDocument = JsonDocument.Parse(json);
            if (ContentShapeValidator.Validate(shapeDocument.RootElement) is { } shapeError)
                return Failure(shapeError.Code, shapeError.Message);
        }
        catch (JsonException exception)
        {
            return Failure("content.parse_error",
                $"Document JSON illisible : {exception.Message}");
        }

        DocumentDto? document;
        try
        {
            document = JsonSerializer.Deserialize<DocumentDto>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Failure("content.parse_error",
                $"Document JSON illisible : {exception.Message}");
        }

        if (document is null)
            return Failure("content.parse_error", "Document vide.");

        if (document.Version is not { } version || version < 1)
            return Failure("content.invalid_document",
                "Le champ version doit être un entier strictement positif.");
        if (version > KnownFormatVersion)
            return Failure("content.version_too_high",
                $"Version {version} inconnue : ce lecteur connaît jusqu'à "
                + $"la version {KnownFormatVersion}.");
        // Read in the invariant culture: a date written 12/24/2026 used to be
        // accepted on an American machine and refused on a French one, and the
        // other way round for 24/12/2026. The same document must load, or not,
        // on every machine.
        if (string.IsNullOrWhiteSpace(document.Date)
            || !IsIsoDate(document.Date))
            return Failure("content.invalid_document",
                "Le champ date doit être une date ISO 8601.");

        if (document.Contents is null)
            return Failure("content.invalid_document",
                "Le champ contents est absent.");

        var order = ImmutableArray.CreateBuilder<ContentId>();
        var entries = ImmutableDictionary.CreateBuilder<ContentId, ContentEntry>();

        foreach (var dto in document.Contents)
        {
            var built = BuildEntry(dto);
            if (built.IsFailure)
                return Result<ContentCatalog>.Failure(built.Error!);
            if (!entries.TryAdd(built.Value.Id, built.Value))
                return Failure("content.duplicate_id",
                    $"Identifiant dupliqué : '{built.Value.Id}'.");
            order.Add(built.Value.Id);
        }

        foreach (var id in order)
        {
            var entry = entries[id];
            if (entry.Era is not { } eraId)
                continue;
            if (entry.Category == ContentCategory.Era)
                return Failure("content.era_on_era",
                    $"'{id}' est une ère : une ère ne s'applique pas"
                    + " à une autre ère.");
            if (!entries.TryGetValue(eraId, out var eraEntry))
                return Failure("content.unknown_era",
                    $"Ère inconnue : '{eraId}'.");
            if (eraEntry.Category != ContentCategory.Era)
                return Failure("content.unknown_era",
                    $"'{eraId}' n'est pas une entrée d'ère.");
        }

        foreach (var id in order)
        {
            foreach (var reference in entries[id].References)
            {
                if (!entries.ContainsKey(reference))
                    return Failure("content.missing_reference",
                        $"'{id}' référence un contenu absent : '{reference}'.");
            }
        }

        var onCycle = FindCycleStart(entries.ToImmutable(), order.ToImmutable());
        if (onCycle is { } cycleStart)
            return Failure("content.cycle",
                $"Dépendance cyclique détectée à partir de '{cycleStart}'.");

        var world = WorldContentLoader.Load(document.World, entries.ToImmutable());
        if (world.IsFailure)
            return Result<ContentCatalog>.Failure(world.Error!);

        return Result<ContentCatalog>.Success(
            new ContentCatalog(version, entries.ToImmutable(),
                order.ToImmutable(), world.Value));
    }

    /// <summary>One entry by id, refused when absent.</summary>
    public Result<ContentEntry> Get(ContentId id)
    {
        if (_entries.TryGetValue(id, out var entry))
            return Result<ContentEntry>.Success(entry);
        return Result<ContentEntry>.Failure(new Error(
            "content.not_found", $"Contenu absent : '{id}'.",
            ErrorSeverity.Error));
    }

    /// <summary>
    /// Entries that point at this one: those whose references contain it, and the
    /// ones that belong to it as their era. This is what the editor shows before
    /// a removal, because the catalog refuses to delete a content something still
    /// points at and a dry refusal explains nothing.
    /// </summary>
    public ImmutableArray<ContentEntry> UsedBy(ContentId id)
    {
        var users = ImmutableArray.CreateBuilder<ContentEntry>();
        foreach (var other in _order)
        {
            if (other == id || !_entries.TryGetValue(other, out var entry))
                continue;
            if (entry.Era == id || ReferencesOf(entry).Contains(id))
                users.Add(entry);
        }

        return users.ToImmutable();
    }

    /// <summary>All entries of one category, in document order.</summary>
    public ImmutableArray<ContentEntry> OfCategory(ContentCategory category)
        => [.. _order
            .Where(id => _entries[id].Category == category)
            .Select(id => _entries[id])];

    /// <summary>All entries that apply to one era, in document order.</summary>
    public ImmutableArray<ContentEntry> OfEra(ContentId era)
        => [.. _order
            .Where(id => _entries[id].Era == era)
            .Select(id => _entries[id])];

    private static Result<ContentEntry> BuildEntry(EntryDto? dto)
    {
        if (dto is null)
            return Result<ContentEntry>.Failure(new Error(
                "content.invalid_document",
                "Une entrée absente du tableau est refusée.",
                ErrorSeverity.Error));
        if (string.IsNullOrWhiteSpace(dto.Id)
            || !ContentId.TryParse(dto.Id, out var id))
            return Result<ContentEntry>.Failure(new Error(
                "content.invalid_id",
                $"Identifiant invalide : '{dto.Id}'.",
                ErrorSeverity.Error));

        var rawCategory = dto.Category;
        if (string.IsNullOrWhiteSpace(rawCategory)
            || !Enum.GetNames<ContentCategory>().Any(name =>
                string.Equals(name, rawCategory,
                    StringComparison.OrdinalIgnoreCase)))
            return Result<ContentEntry>.Failure(new Error(
                "content.unknown_category",
                $"Catégorie inconnue : '{rawCategory ?? "(absent)"}'.",
                ErrorSeverity.Error));
        var category = Enum.Parse<ContentCategory>(rawCategory, ignoreCase: true);

        ContentId? era = null;
        if (!string.IsNullOrWhiteSpace(dto.Era))
        {
            if (!ContentId.TryParse(dto.Era, out var eraId))
                return Result<ContentEntry>.Failure(new Error(
                    "content.invalid_id",
                    $"Identifiant d'ère invalide : '{dto.Era}'.",
                    ErrorSeverity.Error));
            era = eraId;
        }

        var parameters = ImmutableDictionary.CreateBuilder<string, ContentParameter>(
            StringComparer.Ordinal);
        if (dto.Parameters is not null)
        {
            foreach (var (name, parameterDto) in dto.Parameters)
            {
                var parameter = BuildParameter(name, parameterDto);
                if (parameter.IsFailure)
                    return Result<ContentEntry>.Failure(parameter.Error!);
                parameters[name] = parameter.Value;
            }
        }

        var references = ImmutableArray.CreateBuilder<ContentId>();
        if (dto.References is not null)
        {
            foreach (var raw in dto.References)
            {
                if (!ContentId.TryParse(raw, out var reference))
                    return Result<ContentEntry>.Failure(new Error(
                        "content.invalid_id",
                        $"Référence invalide : '{raw}'.",
                        ErrorSeverity.Error));
                references.Add(reference);
            }
        }

        var metadata = BuildMetadata(dto.Metadata);
        if (metadata.IsFailure)
            return Result<ContentEntry>.Failure(metadata.Error!);

        return Result<ContentEntry>.Success(new ContentEntry(
            id, category, era, parameters.ToImmutable(),
            references.ToImmutable(), metadata.Value));
    }

    private static bool IsIsoDate(string value)
    {
        try
        {
            return IsoDateShape.IsMatch(value)
                && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out _);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static Result<ContentParameter> BuildParameter(
        string name, ParameterDto? dto)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ParameterFailure("content.invalid_parameter",
                "Un paramètre sans nom est refusé.");
        if (dto is null || dto.Value.ValueKind == JsonValueKind.Undefined)
            return ParameterFailure("content.invalid_parameter",
                $"Paramètre '{name}' sans valeur.");

        var raw = dto.Value;
        decimal? number = null;
        string? text = null;
        if (raw.ValueKind == JsonValueKind.Null
            && name is "required_skill" or "next_job" or "relation_target" or "relation_kind")
        {
            if (dto.Min is not null || dto.Max is not null)
                return ParameterFailure("content.invalid_parameter",
                    $"Paramètre '{name}' : min et max sont réservés aux nombres.");
            return Result<ContentParameter>.Success(
                new ContentParameter(null, null, null, null, IsNull: true));
        }
        if (raw.ValueKind == JsonValueKind.Number)
        {
            if (!raw.TryGetDecimal(out var parsed))
                return ParameterFailure("content.invalid_parameter",
                    $"Paramètre '{name}' : nombre illisible.");
            number = parsed;
        }
        else if (raw.ValueKind == JsonValueKind.String)
        {
            text = raw.GetString();
        }
        else
        {
            return ParameterFailure("content.invalid_parameter",
                $"Paramètre '{name}' : la valeur doit être un nombre ou une chaîne.");
        }

        if (number is null && (dto.Min is not null || dto.Max is not null))
            return ParameterFailure("content.invalid_parameter",
                $"Paramètre '{name}' : min et max sont réservés aux nombres.");
        if (number is not null
            && dto.Min is { } min && dto.Max is { } max && min > max)
            return ParameterFailure("content.invalid_parameter",
                $"Paramètre '{name}' : min ({min}) est supérieur à max ({max}).");
        if (number is not null && dto.Min is { } low && number < low)
            return ParameterFailure("content.out_of_range",
                $"Paramètre '{name}' : {number} est sous la borne {low}.");
        if (number is not null && dto.Max is { } high && number > high)
            return ParameterFailure("content.out_of_range",
                $"Paramètre '{name}' : {number} dépasse la borne {high}.");

        return Result<ContentParameter>.Success(
            new ContentParameter(number, text, dto.Min, dto.Max));
    }

    private static Result<ContentMetadata?> BuildMetadata(JsonElement raw)
    {
        // Metadata is optional while old content documents are migrated. An
        // explicitly present null or scalar value is still a refusal: it must
        // not be silently treated as an absent legacy field. A non-nullable
        // JsonElement keeps Undefined (absent) distinct from Null.
        if (raw.ValueKind == JsonValueKind.Undefined)
            return Result<ContentMetadata?>.Success(null);
        if (raw.ValueKind != JsonValueKind.Object)
            return MetadataFailure<ContentMetadata?>("content.invalid_document",
                "Les métadonnées d'une entrée doivent être un objet JSON.");
        var element = raw;

        MetadataDto? dto;
        try
        {
            dto = element.Deserialize<MetadataDto>(JsonOptions);
        }
        catch (JsonException exception)
        {
            return MetadataFailure<ContentMetadata?>("content.invalid_document",
                $"Métadonnées illisibles : {exception.Message}");
        }

        if (dto is null)
            return MetadataFailure<ContentMetadata?>("content.invalid_document",
                "Les métadonnées d'une entrée sont vides.");
        if (dto.Version is not { } version || version < 1)
            return MetadataFailure<ContentMetadata?>("content.invalid_document",
                "La version d'une définition doit être un entier strictement positif.");

        var status = ParseStatus(dto.Status);
        if (status is not { } parsedStatus)
            return MetadataFailure<ContentMetadata?>("content.invalid_document",
                $"Statut de définition inconnu : '{dto.Status}'.");

        var provenance = BuildProvenance(dto.Provenance);
        if (provenance.IsFailure)
            return Result<ContentMetadata?>.Failure(provenance.Error!);

        var labels = ImmutableDictionary.CreateBuilder<string, string>(
            StringComparer.OrdinalIgnoreCase);
        if (dto.Labels is not null)
        {
            foreach (var (locale, label) in dto.Labels)
            {
                if (!IsLocaleKey(locale) || string.IsNullOrWhiteSpace(label))
                    return MetadataFailure<ContentMetadata?>("content.invalid_document",
                        $"Localisation invalide pour '{locale}'.");
                if (!labels.TryAdd(locale, label))
                    return MetadataFailure<ContentMetadata?>("content.invalid_document",
                        $"Locale dupliquée : '{locale}'.");
            }
        }

        return Result<ContentMetadata?>.Success(new ContentMetadata(
            version, parsedStatus, provenance.Value, labels.ToImmutable()));
    }

    private static Result<ContentProvenance> BuildProvenance(JsonElement? raw)
    {
        if (raw is not { } element || element.ValueKind != JsonValueKind.Object)
            return MetadataFailure<ContentProvenance>("content.invalid_document",
                "La provenance d'une définition doit être un objet JSON.");

        ProvenanceDto? dto;
        try
        {
            dto = element.Deserialize<ProvenanceDto>(JsonOptions);
        }
        catch (JsonException exception)
        {
            return MetadataFailure<ContentProvenance>("content.invalid_document",
                $"Provenance illisible : {exception.Message}");
        }

        var kind = ParseProvenanceKind(dto?.Kind);
        if (kind is not { } parsedKind)
            return MetadataFailure<ContentProvenance>("content.invalid_document",
                $"Type de provenance inconnu : '{dto?.Kind}'.");
        if (string.IsNullOrWhiteSpace(dto?.Source))
            return MetadataFailure<ContentProvenance>("content.invalid_document",
                "La provenance doit nommer sa source.");

        return Result<ContentProvenance>.Success(new ContentProvenance(
            parsedKind, dto.Source.Trim()));
    }

    private static ContentStatus? ParseStatus(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            "draft" => ContentStatus.Draft,
            "proposed" => ContentStatus.Proposed,
            "validated" => ContentStatus.Validated,
            "obsolete" => ContentStatus.Obsolete,
            _ => null
        };

    private static ContentProvenanceKind? ParseProvenanceKind(string? value)
        => value?.Trim().ToLowerInvariant().Replace('-', '_') switch
        {
            "primary_source" => ContentProvenanceKind.PrimarySource,
            "scientific_synthesis" => ContentProvenanceKind.ScientificSynthesis,
            "debate" => ContentProvenanceKind.Debate,
            "fiction" => ContentProvenanceKind.Fiction,
            _ => null
        };

    private static bool IsLocaleKey(string locale)
    {
        if (string.IsNullOrWhiteSpace(locale) || locale != locale.Trim())
            return false;

        var segments = locale.Split('-');
        if (segments.Length == 0 || segments.Any(segment => segment.Length == 0)
            || !segments[0].All(IsAsciiLetter))
            return false;

        return segments.Skip(1).All(segment => segment.All(character =>
            IsAsciiLetter(character) || IsAsciiDigit(character)));
    }

    private static bool IsAsciiLetter(char character)
        => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool IsAsciiDigit(char character)
        => character is >= '0' and <= '9';

    private static Result<T> MetadataFailure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));

    private static ContentId? FindCycleStart(
        ImmutableDictionary<ContentId, ContentEntry> entries,
        ImmutableArray<ContentId> order)
    {
        // Depth-first over the reference edges: white (unseen), gray (on
        // the current path), black (settled). A gray target is a cycle.
        var state = new Dictionary<ContentId, int>();
        foreach (var start in order)
        {
            if (state.TryGetValue(start, out var seen) && seen == 2)
                continue;
            var stack = new Stack<(ContentId Id, int Next)>();
            stack.Push((start, 0));
            state[start] = 1;
            while (stack.Count > 0)
            {
                var (id, next) = stack.Pop();
                var references = ReferencesOf(entries[id]);
                if (next >= references.Length)
                {
                    state[id] = 2;
                    continue;
                }

                stack.Push((id, next + 1));
                var target = references[next];
                if (!entries.TryGetValue(target, out _))
                    continue; // Missing references are refused earlier.
                if (state.TryGetValue(target, out var targetState))
                {
                    if (targetState == 1)
                        return target;
                    continue;
                }

                state[target] = 1;
                stack.Push((target, 0));
            }
        }

        return null;
    }

    /// <summary>
    /// Explicit references plus the semantic references used by jobs and
    /// activities. Invalid semantic text is ignored here and refused later by
    /// the semantic validator, so legacy catalog reading stays compatible.
    /// </summary>
    private static ImmutableArray<ContentId> ReferencesOf(ContentEntry entry)
    {
        var references = entry.References.ToBuilder();
        if (entry.Category == ContentCategory.Job)
        {
            foreach (var key in new[] { "produces", "required_skill", "next_job" })
            {
                if (entry.Parameters.TryGetValue(key, out var parameter)
                    && ContentId.TryParse(parameter.Text, out var referencedId))
                    references.Add(referencedId);
            }
        }
        if (entry.Category == ContentCategory.Activity)
        {
            foreach (var key in new[]
            {
                "resource", "job", "output", "remainder", "tool", "consumable", "byproduct"
            })
            {
                if (entry.Parameters.TryGetValue(key, out var parameter)
                    && ContentId.TryParse(parameter.Text, out var referencedId))
                    references.Add(referencedId);
            }
        }
        return references.ToImmutable();
    }

    private static Result<ContentParameter> ParameterFailure(
        string code, string message)
        => Result<ContentParameter>.Failure(
            new Error(code, message, ErrorSeverity.Error));

    private static Result<ContentCatalog> Failure(string code, string message)
        => Result<ContentCatalog>.Failure(
            new Error(code, message, ErrorSeverity.Error));

    private sealed record DocumentDto(
        int? Version, string? Date, List<EntryDto?>? Contents, JsonElement World);

    private sealed record EntryDto(
        string? Id, string? Category, string? Era,
        Dictionary<string, ParameterDto?>? Parameters,
        List<string?>? References,
        JsonElement Metadata);

    private sealed record ParameterDto(JsonElement Value, decimal? Min, decimal? Max);

    private sealed record MetadataDto(
        int? Version, string? Status, JsonElement? Provenance,
        Dictionary<string, string?>? Labels);

    private sealed record ProvenanceDto(string? Kind, string? Source);
}
