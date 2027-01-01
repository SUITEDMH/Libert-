using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// Player-facing access to a family patrimony. Consultation requires membership
/// in the family; every mutation requires the family <see cref="FamilyRole.Head"/>.
/// The stock component remains the persistence format: no second authority or
/// parallel resource registry is introduced.
/// </summary>
public static class FamilyPatrimony
{
    /// <summary>Reads the complete family stock for an authorized member.</summary>
    public static Result<Stock> Read(
        EntityStore store, EntityId viewer, EntityId family)
    {
        ArgumentNullException.ThrowIfNull(store);
        var familyCheck = RequireFamily(store, family);
        if (familyCheck.IsFailure)
            return Result<Stock>.Failure(familyCheck.Error!);
        var access = AuthorizeRead(store, viewer, family);
        if (access.IsFailure)
            return Result<Stock>.Failure(access.Error!);

        var current = store.Get<Stock>(family);
        if (current.IsFailure)
        {
            return current.Error?.Code == "entity.component_missing"
                ? Result<Stock>.Success(Stock.Empty)
                : Result<Stock>.Failure(current.Error!);
        }

        var validation = Stocks.Validate(current.Value);
        return validation.IsFailure
            ? Result<Stock>.Failure(validation.Error!)
            : Result<Stock>.Success(current.Value);
    }

    /// <summary>Reads one resource for an authorized family member.</summary>
    public static Result<long> Quantity(
        EntityStore store, EntityId viewer, EntityId family, ContentId resource)
    {
        ArgumentNullException.ThrowIfNull(store);
        var familyCheck = RequireFamily(store, family);
        return familyCheck.IsFailure
            ? Result<long>.Failure(familyCheck.Error!)
            : Stocks.Quantity(store, viewer, family, resource);
    }

    /// <summary>Adds resources to the family stock as its Head.</summary>
    public static Result Add(
        EntityStore store, EntityId actor, EntityId family,
        ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        var familyCheck = RequireFamily(store, family);
        return familyCheck.IsFailure
            ? Result.Failure(familyCheck.Error!)
            : Stocks.Add(store, actor, family, resource, quantity);
    }

    /// <summary>Removes resources from the family stock as its Head.</summary>
    public static Result Remove(
        EntityStore store, EntityId actor, EntityId family,
        ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        var familyCheck = RequireFamily(store, family);
        return familyCheck.IsFailure
            ? Result.Failure(familyCheck.Error!)
            : Stocks.Remove(store, actor, family, resource, quantity);
    }

    /// <summary>
    /// Transfers resources out of the family stock as its Head. If the
    /// destination is another family, its Head must authorize that mutation too.
    /// </summary>
    public static Result Transfer(
        EntityStore store, EntityId actor, EntityId family,
        EntityId destination, ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        var familyCheck = RequireFamily(store, family);
        return familyCheck.IsFailure
            ? Result.Failure(familyCheck.Error!)
            : Trades.Give(store, actor, family, destination, resource, quantity);
    }

    internal static bool IsFamily(EntityStore store, EntityId holder)
        => store.Get<Family>(holder).IsSuccess;

    internal static Result AuthorizeRead(
        EntityStore store, EntityId viewer, EntityId family)
    {
        if (!IsFamily(store, family))
            return Result.Success();
        return AuthorizeMembership(store, viewer, family, requireHead: false);
    }

    internal static Result AuthorizeWrite(
        EntityStore store, EntityId actor, EntityId family)
    {
        if (!IsFamily(store, family))
            return Result.Success();
        return AuthorizeMembership(store, actor, family, requireHead: true);
    }

    internal static Error ReadDenied()
        => new("family.patrimony_read_denied",
            "Only members of the family can consult its patrimony.",
            ErrorSeverity.Error);

    internal static Error WriteDenied()
        => new("family.patrimony_write_denied",
            "Only the Head of the family can modify its patrimony.",
            ErrorSeverity.Error);

    private static Result AuthorizeMembership(
        EntityStore store, EntityId actor, EntityId family, bool requireHead)
    {
        var membership = store.Get<FamilyMembership>(actor);
        if (membership.IsFailure)
        {
            return membership.Error?.Code is "entity.component_missing" or "entity.unknown"
                ? Result.Failure(requireHead ? WriteDenied() : ReadDenied())
                : Result.Failure(membership.Error!);
        }

        var value = membership.Value;
        if (value.Family != family || !Enum.IsDefined(value.Role)
            || (requireHead && value.Role != FamilyRole.Head))
            return Result.Failure(requireHead ? WriteDenied() : ReadDenied());
        return Result.Success();
    }

    private static Result<Family> RequireFamily(
        EntityStore store, EntityId family)
    {
        var current = store.Get<Family>(family);
        if (current.IsFailure)
        {
            return current.Error?.Code == "entity.component_missing"
                ? Failure<Family>("family.not_a_family",
                    $"Entity '{family}' is not a family.")
                : Result<Family>.Failure(current.Error!);
        }
        if (string.IsNullOrWhiteSpace(current.Value.Name))
            return Failure<Family>("family.name_invalid",
                $"Family '{family}' has an invalid name.");
        return current;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
