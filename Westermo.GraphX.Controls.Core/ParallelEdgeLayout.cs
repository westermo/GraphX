using System.Collections.Generic;
using Westermo.GraphX.Common.Interfaces;

namespace Westermo.GraphX.Controls.Core;

/// <summary>
/// Reads and writes the parallel-edge state of a UI edge view. Implement as a struct so that
/// <see cref="ParallelEdgeLayout{TVertex,TEdge,TView}.Update{TAccessor}"/> is specialised per accessor and
/// the calls are devirtualised (no interface dispatch, no boxing).
/// </summary>
/// <typeparam name="TView">UI edge control type.</typeparam>
public interface IParallelEdgeAccessor<in TView>
{
    /// <summary>
    /// Returns whether the edge view takes part in parallel edge grouping.
    /// </summary>
    bool CanBeParallel(TView view);

    /// <summary>
    /// Returns whether an edge that has no parallel siblings is still marked parallel (with the offset a group of
    /// one would get). WPF returns true to keep its original rendering, which gates connection point projection
    /// and label flipping on <c>IsParallel</c>; Avalonia returns false and clears such edges.
    /// </summary>
    bool MarkSingleEdgesParallel { get; }

    /// <summary>
    /// Marks the edge view as not parallel. Implementations should only invalidate the view when its
    /// state actually changes.
    /// </summary>
    void ClearParallel(TView view);

    /// <summary>
    /// Marks the edge view as parallel with the specified side offset. Implementations should only
    /// invalidate the view when its state actually changes.
    /// </summary>
    void SetParallel(TView view, int offset);
}

/// <summary>
/// Groups edges that connect the same pair of vertices and assigns each of them a side offset so they can be
/// drawn next to each other instead of on top of each other.
/// </summary>
/// <remarks>
/// <para>
/// Edges are grouped by their unordered (source ID, target ID) pair. Self-loops, edges whose view reports
/// <see cref="IParallelEdgeAccessor{TView}.CanBeParallel"/> = false, and edges with both a source and a target
/// connection point are excluded. Groups of a single edge are not parallel unless the accessor reports
/// <see cref="IParallelEdgeAccessor{TView}.MarkSingleEdgesParallel"/>. Within a group, edges without
/// connection points keep their relative order and come first; edges with one connection point are moved to
/// the end (they are marked parallel, but their offset is overridden during rendering).
/// </para>
/// <para>
/// An instance keeps its grouping buffers between calls, so repeated updates do not allocate once warmed up.
/// It is not thread-safe; use one instance per graph area on the UI thread.
/// </para>
/// </remarks>
public sealed class ParallelEdgeLayout<TVertex, TEdge, TView>
    where TVertex : class, IGraphXVertex
    where TEdge : class, IGraphXEdge<TVertex>
{
    private readonly Dictionary<(long, long), List<KeyValuePair<TEdge, TView>>> _groups = [];
    private readonly Stack<List<KeyValuePair<TEdge, TView>>> _listPool = new();
    private readonly List<KeyValuePair<TEdge, TView>> _withConnectionPoints = [];

    /// <summary>
    /// Recomputes the parallel state of all <paramref name="edges"/>.
    /// </summary>
    /// <param name="edges">Edge data to edge view map to process.</param>
    /// <param name="parallelEdgeDistance">Distance between two neighbouring parallel edges.</param>
    /// <param name="accessor">Accessor used to read and apply the per-view parallel state.</param>
    public void Update<TAccessor>(Dictionary<TEdge, TView> edges, int parallelEdgeDistance, TAccessor accessor)
        where TAccessor : struct, IParallelEdgeAccessor<TView>
    {
        try
        {
            foreach (var pair in edges)
            {
                var edge = pair.Key;
                if (!accessor.CanBeParallel(pair.Value) || edge.IsSelfLoop
                    || edge is { SourceConnectionPointId: not null, TargetConnectionPointId: not null })
                {
                    accessor.ClearParallel(pair.Value);
                    continue;
                }

                // Normalized key (smaller ID first) so that A->B and B->A share a group.
                var sourceId = edge.Source.ID;
                var targetId = edge.Target.ID;
                var key = sourceId < targetId ? (sourceId, targetId) : (targetId, sourceId);
                if (!_groups.TryGetValue(key, out var group))
                {
                    group = _listPool.Count > 0 ? _listPool.Pop() : [];
                    _groups[key] = group;
                }

                group.Add(pair);
            }

            foreach (var group in _groups.Values)
            {
                if (group.Count == 1 && !accessor.MarkSingleEdgesParallel)
                {
                    accessor.ClearParallel(group[0].Value);
                    continue;
                }

                ApplyGroup(group, parallelEdgeDistance, accessor);
            }
        }
        finally
        {
            foreach (var group in _groups.Values)
            {
                group.Clear();
                _listPool.Push(group);
            }

            _groups.Clear();
            _withConnectionPoints.Clear();
        }
    }

    private void ApplyGroup<TAccessor>(List<KeyValuePair<TEdge, TView>> group, int parallelEdgeDistance,
        TAccessor accessor)
        where TAccessor : struct, IParallelEdgeAccessor<TView>
    {
        // Stable partition: edges without connection points first, preserving their relative order.
        var countWithoutCp = 0;
        _withConnectionPoints.Clear();
        for (var i = 0; i < group.Count; i++)
        {
            var e = group[i];
            if (e.Key.SourceConnectionPointId.HasValue || e.Key.TargetConnectionPointId.HasValue)
                _withConnectionPoints.Add(e);
            else
                group[countWithoutCp++] = e;
        }

        for (var i = 0; i < _withConnectionPoints.Count; i++)
            group[countWithoutCp + i] = _withConnectionPoints[i];

        var firstSource = group[0].Key.Source;
        // Alternate sides with each step.
        var side = 1;
        var even = countWithoutCp % 2 == 0;
        // For an even number of edges the first offset is a half step from the centre line.
        var initialOffset = even ? parallelEdgeDistance / 2 : 0;

        for (var i = 0; i < group.Count; i++)
        {
            var pair = group[i];
            var offset = side * (initialOffset + parallelEdgeDistance * ((i + (even ? 0 : 1)) / 2));
            // Edges running in the opposite direction mirror the offset.
            accessor.SetParallel(pair.Value, pair.Key.Source == firstSource ? offset : -offset);
            side = -side;
        }
    }
}
