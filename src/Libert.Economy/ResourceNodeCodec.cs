using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// The stored form of a resource node: the item it yields and what is left. A node
/// with nothing left should have been removed, so a zero here is refused rather than
/// carried around as a ghost.
/// </summary>
public sealed class ResourceNodeCodec : IComponentCodec<ResourceNode>
{
    public ContentId Key { get; } = ContentId.Parse("economy.resource_node");

    public string Write(ResourceNode component)
    {
        if (string.IsNullOrEmpty(component.Item.Value))
            throw new InvalidOperationException("A resource node needs an item.");
        if (component.Quantity is <= 0 or > ResourceNode.MaxQuantity)
            throw new InvalidOperationException(
                $"A resource node holds between 1 and {ResourceNode.MaxQuantity}.");

        return new JsonObject
        {
            ["item"] = component.Item.Value,
            ["quantity"] = component.Quantity,
            ["capacity"] = component.FullCapacity
        }.ToJsonString();
    }

    public Result<ResourceNode> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj)
            return Invalid("The resource node must be a JSON object.");

        if (obj["item"] is not JsonValue itemValue
            || !itemValue.TryGetValue<string>(out var itemText)
            || !ContentId.TryParse(itemText, out var item))
            return Invalid("A resource node needs a valid item identifier.");

        if (obj["quantity"] is not JsonValue quantityValue
            || !quantityValue.TryGetValue<int>(out var quantity)
            || quantity is <= 0 or > ResourceNode.MaxQuantity)
            return Invalid(
                $"A resource node holds between 1 and {ResourceNode.MaxQuantity}.");

        // The capacity is optional: a node saved before it existed can hold what it
        // carries and no more, instead of failing to load.
        var capacity = quantity;
        if (obj["capacity"] is { } capacityNode)
        {
            if (capacityNode is not JsonValue capacityValue
                || !capacityValue.TryGetValue<int>(out capacity)
                || capacity is <= 0 or > ResourceNode.MaxQuantity
                || capacity < quantity)
                return Invalid(
                    "A resource node capacity is between what it holds and "
                    + $"{ResourceNode.MaxQuantity}.");
        }

        return Result<ResourceNode>.Success(new ResourceNode(item, quantity, capacity));
    }

    private static Result<ResourceNode> Invalid(string message)
        => Result<ResourceNode>.Failure(new Error(
            "economy.invalid_resource_node", message, ErrorSeverity.Error));
}
