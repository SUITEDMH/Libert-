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
        ArgumentNullException.ThrowIfNull(component);
        if (!ContentId.TryParse(component.Item.Value, out _))
            throw new InvalidOperationException("A resource node needs a valid item.");
        if (component.Quantity is <= 0 or > ResourceNode.MaxQuantity)
            throw new InvalidOperationException(
                $"A resource node holds between 1 and {ResourceNode.MaxQuantity}.");
        if (component.Capacity < 0 || component.Capacity > ResourceNode.MaxQuantity
            || component.Capacity > 0 && component.Capacity < component.Quantity)
            throw new InvalidOperationException(
                "A resource node capacity cannot be below what it holds or above the maximum.");

        return new JsonObject
        {
            ["item"] = component.Item.Value,
            ["quantity"] = component.Quantity,
            ["capacity"] = component.FullCapacity
        }.ToJsonString();
    }

    public Result<ResourceNode> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The resource node is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasOnlyProperties(root, ["item", "quantity", "capacity"])
                || !ComponentCodecJson.TryGetString(root, "item", out var itemText)
                || !ContentId.TryParse(itemText, out var item)
                || !ComponentCodecJson.TryGetInt32(root, "quantity", out var quantity)
                || quantity is <= 0 or > ResourceNode.MaxQuantity)
                return Invalid("The resource node needs a valid item and quantity.");

            // The capacity is optional: a node saved before it existed can hold what it
            // carries and no more, instead of failing to load.
            var capacity = quantity;
            if (root.TryGetProperty("capacity", out var capacityElement))
            {
                if (capacityElement.ValueKind != JsonValueKind.Number
                    || !capacityElement.TryGetInt32(out capacity)
                    || capacity is <= 0 or > ResourceNode.MaxQuantity
                    || capacity < quantity)
                    return Invalid(
                        "A resource node capacity is between what it holds and "
                        + $"{ResourceNode.MaxQuantity}.");
            }

            return Result<ResourceNode>.Success(new ResourceNode(item, quantity, capacity));
        }
    }

    private static Result<ResourceNode> Invalid(string message)
        => Result<ResourceNode>.Failure(
            new Error("economy.invalid_resource_node", message, ErrorSeverity.Error));
}
