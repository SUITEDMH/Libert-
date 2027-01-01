using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Simulation.Activities;

/// <summary>Versioned strict codec for the pending activity queue.</summary>
public sealed class DeferredActivityEffectQueueCodec
    : IComponentCodec<DeferredActivityEffectQueue>
{
    public ContentId Key { get; } = ContentId.Parse("activities.deferred_queue");

    public string Write(DeferredActivityEffectQueue component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var valid = component.Validate();
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);

        var effects = new JsonArray();
        foreach (var effect in component.Effects)
            effects.Add(WriteEffect(effect));
        return new JsonObject
        {
            ["version"] = 1,
            ["effects"] = effects
        }.ToJsonString();
    }

    public Result<DeferredActivityEffectQueue> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The deferred effect queue is not valid, unambiguous JSON.");

        using (document)
        {
            try
            {
                var root = document.RootElement;
                if (!ComponentCodecJson.HasClosedProperties(root, ["version", "effects"])
                    || !ComponentCodecJson.TryGetInt32(root, "version", out var version)
                    || version != 1
                    || !root.TryGetProperty("effects", out var effectsElement)
                    || effectsElement.ValueKind != JsonValueKind.Array)
                    return Invalid("The deferred effect queue fields are invalid.");

                var effects = ImmutableArray.CreateBuilder<DeferredActivityEffect>();
                foreach (var element in effectsElement.EnumerateArray())
                {
                    var effect = ReadEffect(element);
                    if (effect.IsFailure)
                        return Result<DeferredActivityEffectQueue>.Failure(effect.Error!);
                    effects.Add(effect.Value);
                }

                var queue = new DeferredActivityEffectQueue(effects.ToImmutable());
                var valid = queue.Validate();
                return valid.IsFailure
                    ? Result<DeferredActivityEffectQueue>.Failure(valid.Error!)
                    : Result<DeferredActivityEffectQueue>.Success(queue);
            }
            catch (Exception exception) when (exception is JsonException
                or ArgumentException or InvalidOperationException or FormatException
                or OverflowException or NotSupportedException or NullReferenceException)
            {
                return Invalid(exception.Message);
            }
        }
    }

    private static Result<DeferredActivityEffect> ReadEffect(JsonElement element)
    {
        if (!ComponentCodecJson.HasClosedProperties(element,
                ["id", "version", "context", "dueAtTicks", "correlationId",
                    "effectId", "parameters"])
            || !ComponentCodecJson.TryGetGuid(element, "id", out var id)
            || !ComponentCodecJson.TryGetInt32(element, "version", out var version)
            || version <= 0
            || !element.TryGetProperty("context", out var contextElement)
            || !ComponentCodecJson.TryGetGuid(element, "correlationId", out var correlationId)
            || !ComponentCodecJson.TryGetInt64(element, "dueAtTicks", out var dueAtTicks)
            || !ComponentCodecJson.TryGetString(element, "effectId", out var effectIdText)
            || !ContentId.TryParse(effectIdText, out var effectId)
            || !element.TryGetProperty("parameters", out var parametersElement)
            || parametersElement.ValueKind != JsonValueKind.Array)
            return InvalidEffect("A deferred effect field is invalid.");

        if (!TryReadContext(contextElement, out var context)
            || dueAtTicks < context.Instant.Ticks)
            return InvalidEffect("A deferred effect context or deadline is invalid.");

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in parametersElement.EnumerateArray())
        {
            if (!ComponentCodecJson.HasClosedProperties(parameter, ["key", "value"])
                || !ComponentCodecJson.TryGetString(parameter, "key", out var key)
                || string.IsNullOrWhiteSpace(key)
                || !ComponentCodecJson.TryGetString(parameter, "value", out var value)
                || value is null
                || !parameters.TryAdd(key, value))
                return InvalidEffect("A deferred effect parameter is invalid.");
        }

        try
        {
            return Result<DeferredActivityEffect>.Success(new DeferredActivityEffect(
                new EventId(id), version, context, new SimulationInstant(dueAtTicks),
                correlationId, effectId, parameters));
        }
        catch (Exception exception) when (exception is ArgumentException
            or InvalidOperationException or OverflowException)
        {
            return InvalidEffect(exception.Message);
        }
    }

    private static bool TryReadContext(JsonElement element, out ActivityContext context)
    {
        context = default;
        if (!ComponentCodecJson.HasClosedProperties(element,
                ["definitionId", "definitionVersion", "sessionId", "actor",
                    "target", "instantTicks"])
            || !ComponentCodecJson.TryGetString(element, "definitionId", out var definitionText)
            || !ContentId.TryParse(definitionText, out var definitionId)
            || !ComponentCodecJson.TryGetInt32(element, "definitionVersion", out var definitionVersion)
            || definitionVersion <= 0
            || !ComponentCodecJson.TryGetGuid(element, "sessionId", out var sessionId)
            || !ComponentCodecJson.TryGetGuid(element, "actor", out var actor)
            || !element.TryGetProperty("target", out var targetElement)
            || !ComponentCodecJson.TryGetInt64(element, "instantTicks", out var instantTicks)
            || instantTicks < 0)
            return false;

        EntityId? target = null;
        if (targetElement.ValueKind == JsonValueKind.String)
        {
            if (!Guid.TryParse(targetElement.GetString(), out var targetGuid)
                || targetGuid == Guid.Empty)
                return false;
            target = new EntityId(targetGuid);
        }
        else if (targetElement.ValueKind != JsonValueKind.Null)
        {
            return false;
        }

        try
        {
            context = new ActivityContext(
                new ActivityDefinition(definitionId, definitionVersion),
                new SessionId(sessionId), new EntityId(actor),
                new SimulationInstant(instantTicks), target);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException
            or InvalidOperationException or OverflowException)
        {
            return false;
        }
    }

    private static JsonObject WriteEffect(DeferredActivityEffect effect)
    {
        var parameters = new JsonArray();
        foreach (var pair in effect.Parameters
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            parameters.Add(new JsonObject
            {
                ["key"] = pair.Key,
                ["value"] = pair.Value
            });
        }

        var context = effect.Context;
        return new JsonObject
        {
            ["id"] = effect.Id.Value.ToString("D"),
            ["version"] = effect.Version,
            ["context"] = new JsonObject
            {
                ["definitionId"] = context.Definition.Id.Value,
                ["definitionVersion"] = context.Definition.Version,
                ["sessionId"] = context.SessionId.Value.ToString("D"),
                ["actor"] = context.Actor.Value.ToString("D"),
                ["target"] = context.Target is { } target
                    ? target.Value.ToString("D")
                    : null,
                ["instantTicks"] = context.Instant.Ticks
            },
            ["dueAtTicks"] = effect.DueAt.Ticks,
            ["correlationId"] = effect.CorrelationId.ToString("D"),
            ["effectId"] = effect.EffectId.Value,
            ["parameters"] = parameters
        };
    }

    private static Result<DeferredActivityEffect> InvalidEffect(string message)
        => Result<DeferredActivityEffect>.Failure(new Error(
            "activities.queue_invalid", message, ErrorSeverity.Error));

    private static Result<DeferredActivityEffectQueue> Invalid(string message)
        => Result<DeferredActivityEffectQueue>.Failure(new Error(
            "activities.queue_invalid", message, ErrorSeverity.Error));
}
