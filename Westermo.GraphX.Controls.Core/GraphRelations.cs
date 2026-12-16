using System;
using System.Collections.Generic;
using QuikGraph;
using Westermo.GraphX.Common.Enums;

namespace Westermo.GraphX.Controls.Core;

/// <summary>
/// Resolves the UI controls related to a vertex or an edge (neighbour vertices, connected edges, edge endpoints)
/// from the graph data model and the graph area's data-to-control maps.
/// </summary>
/// <remarks>
/// All methods append to a caller-supplied result list and look up controls by data object, so the cost is
/// proportional to the degree of the queried vertex rather than to the size of the graph.
/// </remarks>
public static class GraphRelations
{
    /// <summary>
    /// Appends the controls of the vertices adjacent to <paramref name="vertex"/>. Each neighbour is added once;
    /// for <see cref="EdgesType.All"/> the sources of incoming edges come before the targets of outgoing edges.
    /// </summary>
    /// <remarks>Like the QuikGraph adjacency methods it uses, this throws if the vertex is not part of the graph.</remarks>
    public static void CollectNeighbourControls<TVertex, TEdge, TControl, TResult>(
        IBidirectionalGraph<TVertex, TEdge> graph, TVertex vertex, EdgesType edgesType,
        Dictionary<TVertex, TControl> vertexControls, List<TResult> result)
        where TVertex : notnull
        where TEdge : IEdge<TVertex>
        where TControl : TResult
    {
        ArgumentNullException.ThrowIfNull(graph);
        var seen = Scratch<TVertex>.Rent();
        try
        {
            if (edgesType is EdgesType.All or EdgesType.In)
            {
                foreach (var edge in graph.InEdges(vertex))
                    AddVertexControl(edge.Source, seen, vertexControls, result);
            }

            if (edgesType is EdgesType.All or EdgesType.Out)
            {
                foreach (var edge in graph.OutEdges(vertex))
                    AddVertexControl(edge.Target, seen, vertexControls, result);
            }
        }
        finally
        {
            Scratch<TVertex>.Return(seen);
        }
    }

    /// <summary>
    /// Appends the controls of the edges connected to <paramref name="vertex"/>. For <see cref="EdgesType.All"/>
    /// outgoing edges come first and a self-loop is only added once.
    /// </summary>
    public static void CollectEdgeControls<TVertex, TEdge, TControl, TResult>(
        IBidirectionalGraph<TVertex, TEdge> graph, TVertex vertex, EdgesType edgesType,
        Dictionary<TEdge, TControl> edgeControls, List<TResult> result)
        where TVertex : notnull
        where TEdge : IEdge<TVertex>
        where TControl : TResult
    {
        ArgumentNullException.ThrowIfNull(graph);
        var includeOut = edgesType is EdgesType.All or EdgesType.Out;
        var includeIn = edgesType is EdgesType.All or EdgesType.In;

        if (includeOut && graph.TryGetOutEdges(vertex, out var outEdges))
        {
            foreach (var edge in outEdges)
                if (edgeControls.TryGetValue(edge, out var control))
                    result.Add(control);
        }

        if (includeIn && graph.TryGetInEdges(vertex, out var inEdges))
        {
            var comparer = EqualityComparer<TVertex>.Default;
            foreach (var edge in inEdges)
            {
                // A self-loop is both an in- and an out-edge; it was already added with the out-edges.
                if (includeOut && comparer.Equals(edge.Source, edge.Target)) continue;
                if (edgeControls.TryGetValue(edge, out var control))
                    result.Add(control);
            }
        }
    }

    /// <summary>
    /// Appends the edge and/or vertex controls related to <paramref name="vertex"/> through its incoming and/or
    /// outgoing edges. Edge controls come first, then the opposite endpoint vertex control of each edge
    /// (not de-duplicated).
    /// </summary>
    public static void CollectRelatedControls<TVertex, TEdge, TVertexControl, TEdgeControl, TResult>(
        IBidirectionalGraph<TVertex, TEdge> graph, TVertex vertex, GraphControlType resultType,
        EdgesType edgesType, Dictionary<TVertex, TVertexControl> vertexControls,
        Dictionary<TEdge, TEdgeControl> edgeControls, List<TResult> result)
        where TVertex : notnull
        where TEdge : IEdge<TVertex>
        where TVertexControl : TResult
        where TEdgeControl : TResult
    {
        ArgumentNullException.ThrowIfNull(graph);
        IEnumerable<TEdge>? inEdges = null;
        IEnumerable<TEdge>? outEdges = null;
        if (edgesType is EdgesType.In or EdgesType.All)
            graph.TryGetInEdges(vertex, out inEdges);
        if (edgesType is EdgesType.Out or EdgesType.All)
            graph.TryGetOutEdges(vertex, out outEdges);

        if (resultType is GraphControlType.Edge or GraphControlType.VertexAndEdge)
        {
            if (inEdges != null)
                foreach (var edge in inEdges)
                    if (edgeControls.TryGetValue(edge, out var control))
                        result.Add(control);
            if (outEdges != null)
                foreach (var edge in outEdges)
                    if (edgeControls.TryGetValue(edge, out var control))
                        result.Add(control);
        }

        if (resultType is not (GraphControlType.Vertex or GraphControlType.VertexAndEdge)) return;

        if (inEdges != null)
            foreach (var edge in inEdges)
                if (edge.Source is not null && vertexControls.TryGetValue(edge.Source, out var control))
                    result.Add(control);
        if (outEdges != null)
            foreach (var edge in outEdges)
                if (edge.Target is not null && vertexControls.TryGetValue(edge.Target, out var control))
                    result.Add(control);
    }

    /// <summary>
    /// Appends the target and then the source vertex control of <paramref name="edge"/>, if present.
    /// </summary>
    public static void CollectEndpointControls<TVertex, TEdge, TControl, TResult>(TEdge edge,
        Dictionary<TVertex, TControl> vertexControls, List<TResult> result)
        where TVertex : notnull
        where TEdge : IEdge<TVertex>
        where TControl : TResult
    {
        if (edge.Target is not null && vertexControls.TryGetValue(edge.Target, out var target))
            result.Add(target);
        if (edge.Source is not null && vertexControls.TryGetValue(edge.Source, out var source))
            result.Add(source);
    }

    private static void AddVertexControl<TVertex, TControl, TResult>(TVertex vertex, HashSet<TVertex> seen,
        Dictionary<TVertex, TControl> vertexControls, List<TResult> result)
        where TVertex : notnull
        where TControl : TResult
    {
        if (!seen.Add(vertex)) return;
        if (vertexControls.TryGetValue(vertex, out var control))
            result.Add(control);
    }

    /// <summary>
    /// Per-thread reusable set used for de-duplication, so neighbour lookups do not allocate once warmed up.
    /// </summary>
    private static class Scratch<T> where T : notnull
    {
        /// <summary>
        /// Sets that grew beyond this many items are not cached: HashSet.Clear() clears the whole bucket
        /// array (proportional to capacity), so keeping a set grown by a high-degree vertex would make every
        /// later small lookup pay graph-sized clearing cost.
        /// </summary>
        private const int MaxCachedCount = 256;

        [ThreadStatic] private static HashSet<T>? _cached;

        public static HashSet<T> Rent()
        {
            var set = _cached ?? [];
            _cached = null;
            return set;
        }

        public static void Return(HashSet<T> set)
        {
            if (set.Count > MaxCachedCount) return;
            set.Clear();
            _cached = set;
        }
    }
}
