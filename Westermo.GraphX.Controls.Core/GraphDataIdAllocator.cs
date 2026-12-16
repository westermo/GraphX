using System;
using System.Collections.Generic;
using System.Diagnostics;
using Westermo.GraphX.Common.Interfaces;

namespace Westermo.GraphX.Controls.Core;

/// <summary>
/// Allocates unique, positive data object IDs for graph vertices and edges.
/// </summary>
/// <remarks>
/// Vertex and edge IDs are tracked in separate ID spaces. The ID sets are supplied by the owner so that
/// existing (protected) collections on the UI graph area can stay the single source of truth.
/// </remarks>
public sealed class GraphDataIdAllocator
{
    private int _nextVertexId = 1;
    private int _nextEdgeId = 1;

    /// <summary>
    /// Creates an allocator with its own, empty ID sets.
    /// </summary>
    public GraphDataIdAllocator() : this([], [])
    {
    }

    /// <summary>
    /// Creates an allocator that tracks used IDs in the supplied sets.
    /// </summary>
    /// <param name="vertexIds">Set of vertex IDs that are already in use.</param>
    /// <param name="edgeIds">Set of edge IDs that are already in use.</param>
    public GraphDataIdAllocator(HashSet<long> vertexIds, HashSet<long> edgeIds)
    {
        VertexIds = vertexIds ?? throw new ArgumentNullException(nameof(vertexIds));
        EdgeIds = edgeIds ?? throw new ArgumentNullException(nameof(edgeIds));
    }

    /// <summary>
    /// Gets the set of vertex IDs currently known to be in use.
    /// </summary>
    public HashSet<long> VertexIds { get; }

    /// <summary>
    /// Gets the set of edge IDs currently known to be in use.
    /// </summary>
    public HashSet<long> EdgeIds { get; }

    /// <summary>
    /// Returns the lowest unused ID (starting from the last allocated one) and marks it as used.
    /// </summary>
    /// <param name="isVertex">True to allocate from the vertex ID space, false for the edge ID space.</param>
    public int NextId(bool isVertex)
    {
        if (isVertex)
            return Next(VertexIds, ref _nextVertexId);
        return Next(EdgeIds, ref _nextEdgeId);
    }

    private static int Next(HashSet<long> used, ref int counter)
    {
        while (used.Contains(counter))
            counter++;
        used.Add(counter);
        return counter;
    }

    /// <summary>
    /// Rebuilds the used-ID set of one ID space from <paramref name="items"/> and assigns new IDs to all
    /// items whose ID is -1 (unassigned).
    /// </summary>
    /// <param name="items">Data objects to process.</param>
    /// <param name="isVertex">True if the items are vertices, false if they are edges.</param>
    /// <param name="nextId">
    /// ID factory used for items without an ID. Allows the owner to keep an overridable ID generation hook;
    /// pass <see cref="NextId"/> for the default behaviour.
    /// </param>
    public void ResolveIds<T>(IEnumerable<T> items, bool isVertex, Func<bool, int> nextId)
        where T : class, IIdentifiableGraphDataObject
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(nextId);

        var used = isVertex ? VertexIds : EdgeIds;
        used.Clear();
        if (isVertex) _nextVertexId = 1;
        else _nextEdgeId = 1;

        // Enumerate once (items may be a single-use sequence): register all assigned IDs so new IDs never
        // collide with them, and collect unassigned items. The list is only allocated when needed.
        List<T>? unassigned = null;
        foreach (var item in items)
        {
            if (item.ID == -1)
            {
                (unassigned ??= []).Add(item);
                continue;
            }
            var added = used.Add(item.ID);
            Debug.Assert(added,
                $"Duplicate ID '{item.ID}' found while rebuilding the {(isVertex ? "vertex" : "edge")} data ID collection.");
        }

        if (unassigned is null) return;
        foreach (var item in unassigned)
        {
            // Register the ID even if the factory already did (NextId does); a custom factory may not,
            // and later allocations must not reuse it. Re-adding an existing ID is a no-op.
            var id = nextId(isVertex);
            used.Add(id);
            item.ID = id;
        }
    }
}
