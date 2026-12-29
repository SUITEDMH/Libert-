using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// A spatial snapshot of the zone hierarchy. The snapshot is read once and
/// queries prune branches whose bounds do not contain the point. Entries keep
/// their creation order so deepest-zone and shared-border tie rules are the
/// same as <see cref="Zones.At"/>.
///
/// The snapshot is cached per store and invalidated by the store's component
/// and creation-order tokens. A broken hierarchy is still refused by
/// <see cref="Read"/>; callers that need the original per-point behaviour can
/// fall back to <see cref="Zones.At"/> instead of guessing an answer.
/// </summary>
public sealed class ZoneIndex
{
    private const int LeafSize = 4;
    private static readonly ConditionalWeakTable<EntityStore, CacheEntry> Cache = new();

    private readonly ImmutableArray<Entry> _entries;
    private readonly Node? _root;

    private ZoneIndex(ImmutableArray<Entry> entries, Node? root)
    {
        _entries = entries;
        _root = root;
    }

    /// <summary>How many zones were read, including invalid-bounds entries.</summary>
    public int Count => _entries.Length;

    /// <summary>
    /// Reads the hierarchy once, or returns the current cached snapshot. A
    /// broken chain (a parent that is not a zone, a cycle) is refused exactly
    /// as <see cref="Zones.At"/> refuses it. The cache key changes whenever a
    /// Zone component or the creation order changes.
    /// </summary>
    public static Result<ZoneIndex> Read(EntityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        var componentVersion = store.GetComponentVersion(typeof(Zone));
        var orderVersion = store.OrderVersion;
        if (Cache.TryGetValue(store, out var cached)
            && cached.ComponentVersion == componentVersion
            && cached.OrderVersion == orderVersion)
            return cached.Result;

        var result = ReadUncached(store);
        Cache.Remove(store);
        Cache.Add(store, new CacheEntry(componentVersion, orderVersion, result));
        return result;
    }

    private static Result<ZoneIndex> ReadUncached(EntityStore store)
    {
        var entries = ImmutableArray.CreateBuilder<Entry>();
        foreach (var id in store.With<Zone>())
        {
            var zone = store.Get<Zone>(id);
            if (zone.IsFailure)
                return Failure<ZoneIndex>(zone.Error!.Code, zone.Error.Message);

            var ancestors = Zones.Ancestors(store, id);
            if (ancestors.IsFailure)
                return Failure<ZoneIndex>(ancestors.Error!.Code,
                    ancestors.Error.Message);

            entries.Add(new Entry(id, zone.Value.Bounds,
                ancestors.Value.Length, zone.Value.BlocksMovement, entries.Count));
        }

        var immutable = entries.ToImmutable();
        var queryEntries = new List<Entry>(immutable.Length);
        foreach (var entry in immutable)
        {
            // Invalid bounds can never contain a point. Keeping them out of
            // the tree also keeps the bounding-volume construction total for
            // tampered saves; Count still includes the original entry.
            if (entry.Bounds.IsValid)
                queryEntries.Add(entry);
        }

        var queryArray = queryEntries.ToArray();
        var root = Build(queryArray, 0, queryArray.Length);
        return Result<ZoneIndex>.Success(new ZoneIndex(immutable, root));
    }

    /// <summary>
    /// The deepest zone containing the point, or null outside every zone. The
    /// first zone in creation order wins a tie, like <see cref="Zones.At"/>.
    /// </summary>
    public EntityId? DeepestAt(WorldPosition position)
        => Find(position) is { } entry ? entry.Id : null;

    /// <summary>
    /// The rule of <see cref="Zones.IsBlocked"/> without the store: the deepest
    /// zone containing the point decides, and a point outside every zone is
    /// walkable.
    /// </summary>
    public bool IsBlocked(WorldPosition position)
        => Find(position) is { } entry && entry.BlocksMovement;

    private Entry? Find(WorldPosition position)
    {
        Entry? best = null;
        var bestDepth = -1;
        var bestOrder = int.MaxValue;
        Search(_root, position, ref best, ref bestDepth, ref bestOrder);
        return best;
    }

    private static void Search(
        Node? node,
        WorldPosition position,
        ref Entry? best,
        ref int bestDepth,
        ref int bestOrder)
    {
        if (node is null
            || !node.Bounds.Contains(position)
            || node.MaxDepth < bestDepth)
            return;

        if (node.Entries is { } entries)
        {
            for (var index = node.Offset; index < node.Offset + node.Count; index++)
            {
                var entry = entries[index];
                if (!entry.Bounds.Contains(position))
                    continue;
                if (entry.Depth > bestDepth
                    || (entry.Depth == bestDepth && entry.Order < bestOrder))
                {
                    best = entry;
                    bestDepth = entry.Depth;
                    bestOrder = entry.Order;
                }
            }
            return;
        }

        Search(node.Left, position, ref best, ref bestDepth, ref bestOrder);
        Search(node.Right, position, ref best, ref bestDepth, ref bestOrder);
    }

    private static Node? Build(Entry[] entries, int offset, int count)
    {
        if (count == 0)
            return null;

        var bounds = entries[offset].Bounds;
        var maxDepth = entries[offset].Depth;
        for (var index = 1; index < count; index++)
        {
            var entry = entries[offset + index];
            bounds = Union(bounds, entry.Bounds);
            maxDepth = Math.Max(maxDepth, entry.Depth);
        }

        if (count <= LeafSize)
            return new Node(bounds, entries, offset, count, null, null, maxDepth);

        // Int128 makes the span calculation safe even when the two ends are
        // long.MinValue and long.MaxValue. No coordinate arithmetic is needed
        // for containment or for the bounding boxes themselves.
        var axis = WideAxis(bounds);
        Array.Sort(entries, offset, count,
            Comparer<Entry>.Create((left, right) => Compare(left, right, axis)));
        var middle = count / 2;
        var left = Build(entries, offset, middle);
        var right = Build(entries, offset + middle, count - middle);
        return new Node(bounds, null, 0, 0, left, right, maxDepth);
    }

    private static int WideAxis(ZoneBounds bounds)
    {
        var xSpan = (Int128)bounds.MaxX - bounds.MinX;
        var ySpan = (Int128)bounds.MaxY - bounds.MinY;
        return xSpan >= ySpan ? 0 : 1;
    }

    private static int Compare(Entry left, Entry right, int axis)
    {
        var comparison = axis == 0
            ? left.Bounds.MinX.CompareTo(right.Bounds.MinX)
            : left.Bounds.MinY.CompareTo(right.Bounds.MinY);
        if (comparison != 0)
            return comparison;

        comparison = axis == 0
            ? left.Bounds.MaxX.CompareTo(right.Bounds.MaxX)
            : left.Bounds.MaxY.CompareTo(right.Bounds.MaxY);
        if (comparison != 0)
            return comparison;

        return left.Order.CompareTo(right.Order);
    }

    private static ZoneBounds Union(ZoneBounds left, ZoneBounds right)
        => new(
            Math.Min(left.MinX, right.MinX),
            Math.Min(left.MinY, right.MinY),
            Math.Max(left.MaxX, right.MaxX),
            Math.Max(left.MaxY, right.MaxY));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));

    private sealed class CacheEntry(
        long componentVersion, long orderVersion, Result<ZoneIndex> result)
    {
        public long ComponentVersion { get; } = componentVersion;
        public long OrderVersion { get; } = orderVersion;
        public Result<ZoneIndex> Result { get; } = result;
    }

    private sealed class Node(
        ZoneBounds bounds,
        Entry[]? entries,
        int offset,
        int count,
        Node? left,
        Node? right,
        int maxDepth)
    {
        public ZoneBounds Bounds { get; } = bounds;
        public Entry[]? Entries { get; } = entries;
        public int Offset { get; } = offset;
        public int Count { get; } = count;
        public Node? Left { get; } = left;
        public Node? Right { get; } = right;
        public int MaxDepth { get; } = maxDepth;
    }

    private readonly record struct Entry(
        EntityId Id,
        ZoneBounds Bounds,
        int Depth,
        bool BlocksMovement,
        int Order);
}
