using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Core.Entities;

/// <summary>
/// Set of component codecs a session registers at composition. The entity
/// store owner refuses to capture a component whose type has no codec, and
/// refuses to restore a key that is not registered: a save is never written
/// or read half-blind.
/// </summary>
public sealed class ComponentCodecRegistry
{
    private readonly Dictionary<Type, IComponentCodecEntry> _byType = [];
    private readonly Dictionary<ContentId, IComponentCodecEntry> _byKey = [];

    /// <summary>Registers a codec; a duplicate key or component type refuses.</summary>
    public Result Register<TComponent>(IComponentCodec<TComponent> codec)
        where TComponent : IEntityComponent
    {
        ArgumentNullException.ThrowIfNull(codec);

        var key = codec.Key;
        if (key.Value is null || key.Value.Length == 0)
            return Result.Failure(new Error("entity.codec_invalid_key",
                "A component codec needs a valid key.", ErrorSeverity.Error));
        if (_byKey.ContainsKey(key))
            return Result.Failure(new Error("entity.codec_duplicate_key",
                $"A codec is already registered for key '{key}'.",
                ErrorSeverity.Error));
        if (_byType.ContainsKey(typeof(TComponent)))
            return Result.Failure(new Error("entity.codec_duplicate_type",
                $"A codec is already registered for {typeof(TComponent).Name}.",
                ErrorSeverity.Error));

        var entry = new CodecEntry<TComponent>(codec);
        _byKey[key] = entry;
        _byType[typeof(TComponent)] = entry;
        return Result.Success();
    }

    public bool TryGet(Type componentType, out IComponentCodecEntry codec)
        => _byType.TryGetValue(componentType, out codec!);

    public bool TryGetByKey(ContentId key, out IComponentCodecEntry codec)
        => _byKey.TryGetValue(key, out codec!);

    private sealed class CodecEntry<TComponent>(IComponentCodec<TComponent> inner)
        : IComponentCodecEntry where TComponent : IEntityComponent
    {
        public ContentId Key => inner.Key;

        public Type ComponentType => typeof(TComponent);

        public string Write(object component)
            => inner.Write((TComponent)component);

        public Result<object> Read(string json)
        {
            var read = inner.Read(json);
            if (read.IsSuccess)
                return Result<object>.Success(read.Value);

            var error = read.Error ?? new Error("entity.codec_invalid_result",
                $"Codec '{Key}' returned a result that is neither a success nor a failure.",
                ErrorSeverity.Error);
            return Result<object>.Failure(error);
        }
    }
}
