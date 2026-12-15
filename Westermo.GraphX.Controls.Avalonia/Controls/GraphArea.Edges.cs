using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using QuikGraph;
using Westermo.GraphX.Common;
using Westermo.GraphX.Common.Enums;
using Westermo.GraphX.Common.Exceptions;
using Westermo.GraphX.Common.Interfaces;
using Westermo.GraphX.Common.Models;
using Westermo.GraphX.Controls.Behaviours;
using Westermo.GraphX.Controls.Controls.EdgeLabels;
using Westermo.GraphX.Controls.Controls.Misc;
using Westermo.GraphX.Controls.Models;
using Westermo.GraphX.Controls.Models.Interfaces;

namespace Westermo.GraphX.Controls.Controls;

public partial class GraphArea<TVertex, TEdge, TGraph>
    where TVertex : class, IGraphXVertex
    where TEdge : class, IGraphXEdge<TVertex>
    where TGraph : class, IMutableBidirectionalGraph<TVertex, TEdge>
{
    #region Generate Edges (ForVertex, All ... and stuff)

    #region ComputeEdgeRoutesByVertex()

    /// <summary>
    /// Compute new edge routes for all edges of the vertex
    /// </summary>
    /// <param name="vc">Vertex visual control</param>
    /// <param name="vertexDataNeedUpdate">If vertex data inside edge routing algorthm needs to be updated</param>
    internal override void ComputeEdgeRoutesByVertex(VertexControl vc, bool vertexDataNeedUpdate = true)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore is not initialized!");
        LogicCore.ComputeEdgeRoutesByVertex((TVertex)vc.Vertex!,
            vertexDataNeedUpdate ? vc.GetPosition().ToGraphX() : null,
            vertexDataNeedUpdate ? new Size(vc.Bounds.Width, vc.Bounds.Height).ToGraphX() : null);
    }

    #endregion

    #region GenerateAllEdges()

    protected virtual void GenerateAllEdgesInternal(bool isVisibleByDefault = true)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        RemoveAllEdges();

        AutoresolveEdgeIds();

        foreach (var item in LogicCore.Graph.Edges)
        {
            if (item.Source == null || item.Target == null) continue;
            if (!_vertexList.ContainsKey(item.Source) ||
                !_vertexList.TryGetValue(item.Target, out var value)) continue;
            var edgectrl = ControlFactory.CreateEdgeControl(_vertexList[item.Source], value,
                item, _svShowEdgeArrows ?? true, isVisibleByDefault);
            InternalInsertEdge(item, edgectrl);
            //setup path
        }

        if (LogicCore.EnableParallelEdges)
            UpdateParallelEdgesData();

        // Single layout update for all edges
        InvalidateMeasure();

        GenerateEdgeLabels();
    }

    /// <summary>
    /// Generates all possible valid edges for Graph vertexes
    /// </summary>
    /// <param name="isVisibleByDefault">true</param>
    /// <param name="updateLayout">Ensures that layout is properly updated before edges calculation. If you are sure that it is already updated you can set this param to False to increase performance. </param>
    public virtual void GenerateAllEdges(bool isVisibleByDefault = true,
        bool updateLayout = true)
    {
        if (updateLayout) UpdateLayout();
        GenerateAllEdgesInternal(isVisibleByDefault);
    }

    /// <summary>
    /// Update parallel edges information. Only needed to be run when edges has been added manualy and has to track parallel ones.
    /// Essentialy refreshes EdgeControl::IsParallel property
    /// </summary>
    /// <param name="edgeList">Optonal parameter. Specifies initial list of edges. If null then all edges are parsed. Default value is Null.</param>
    public virtual void UpdateParallelEdgesData(Dictionary<TEdge, EdgeControl>? edgeList = null)
    {
        edgeList ??= _edgesList;

        // Clear IsParallel flag - optimized: avoid LINQ allocation.
        // IsParallel/ParallelEdgeOffset are plain properties with no change notification, so any edge
        // whose value actually changes here must be explicitly told to re-measure - otherwise it keeps
        // rendering at its previous (possibly overlapping) offset until something unrelated invalidates
        // it later (e.g. dragging one of its vertices).
        foreach (var edge in edgeList.Values)
        {
            if (!edge.IsParallel) continue;
            edge.IsParallel = false;
            edge.InvalidateMeasure();
        }

        // OPTIMIZATION: Use pooled dictionary to reduce allocations
        var edgeGroups = DictionaryPool<(long, long), List<KeyValuePair<TEdge, EdgeControl>>>.Rent();
        var rentedLists = ListPool<List<KeyValuePair<TEdge, EdgeControl>>>.Rent();

        try
        {
            foreach (var edge in edgeList)
            {
                // Skip edges that can't be parallel
                if (!edge.Value.CanBeParallel || edge.Key.IsSelfLoop) continue;
                if (edge.Key is { SourceConnectionPointId: not null, TargetConnectionPointId: not null }) continue;

                // Create a normalized key (smaller ID first)
                var sourceId = edge.Key.Source.ID;
                var targetId = edge.Key.Target.ID;
                var key = sourceId < targetId ? (sourceId, targetId) : (targetId, sourceId);

                if (!edgeGroups.TryGetValue(key, out var group))
                {
                    group = ListPool<KeyValuePair<TEdge, EdgeControl>>.Rent();
                    rentedLists.Add(group);
                    edgeGroups[key] = group;
                }

                group.Add(edge);
            }

            foreach (var groupKvp in edgeGroups)
            {
                var list = groupKvp.Value;
                if (list.Count <= 1) continue; // Single edges don't need parallel processing

                // Sort in place: edges with connection points go to the end
                list.Sort((a, b) =>
                {
                    var aHasCp = a.Key.SourceConnectionPointId.HasValue || a.Key.TargetConnectionPointId.HasValue;
                    var bHasCp = b.Key.SourceConnectionPointId.HasValue || b.Key.TargetConnectionPointId.HasValue;
                    return aHasCp.CompareTo(bHasCp);
                });

                var first = list[0];

                // Alternate sides with each step
                var viceversa = 1;

                // Count edges without connection points (optimized: avoid TakeWhile/Count)
                var countWithoutCp = 0;
                foreach (var e in list)
                {
                    if (e.Key.SourceConnectionPointId.HasValue || e.Key.TargetConnectionPointId.HasValue)
                        break;
                    countWithoutCp++;
                }

                var even = countWithoutCp % 2 == 0;

                // For even numbers of edges, initial offset is a half step from the center
                var initialOffset = even ? LogicCore!.ParallelEdgeDistance / 2 : 0;

                for (var i = 0; i < list.Count; i++)
                {
                    var kvp = list[i];
                    var previousOffset = kvp.Value.ParallelEdgeOffset;
                    var wasParallel = kvp.Value.IsParallel;
                    kvp.Value.IsParallel = true;

                    var offset = viceversa *
                                 (initialOffset + LogicCore!.ParallelEdgeDistance * ((i + (even ? 0 : 1)) / 2));
                    //if source to target edge
                    if (kvp.Key.Source == first.Key.Source)
                    {
                        kvp.Value.ParallelEdgeOffset = offset;
                    }
                    else //if target to source edge - just switch offsets
                    {
                        kvp.Value.ParallelEdgeOffset = -offset;
                    }

                    if (!wasParallel || previousOffset != kvp.Value.ParallelEdgeOffset)
                        kvp.Value.InvalidateMeasure();

                    //change trigger to opposite
                    viceversa = -viceversa;
                }
            }
        }
        finally
        {
            // Return all pooled lists
            foreach (var list in rentedLists)
            {
                ListPool<KeyValuePair<TEdge, EdgeControl>>.Return(list);
            }

            ListPool<List<KeyValuePair<TEdge, EdgeControl>>>.Return(rentedLists);
            DictionaryPool<(long, long), List<KeyValuePair<TEdge, EdgeControl>>>.Return(edgeGroups);
        }
    }

    #endregion

    #region GenerateEdgesForVertex()

    /// <summary>
    /// Generates and displays edges for specified vertex
    /// </summary>
    /// <param name="vc">Vertex control</param>
    /// <param name="edgeType">Type of edges to display</param>
    /// <param name="isVisibleByDefault">Default edge visibility on layout</param>
    public override void GenerateEdgesForVertex(VertexControl vc, EdgesType edgeType,
        bool isVisibleByDefault = true)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        RemoveAllEdges();

        TEdge[]? inlist = null;
        TEdge[]? outlist = null;
        switch (edgeType)
        {
            case EdgesType.Out:
                outlist = [.. LogicCore.Graph.OutEdges((TVertex)vc.Vertex!)];
                break;
            case EdgesType.In:
                inlist = [.. LogicCore.Graph.InEdges((TVertex)vc.Vertex!)];
                break;
            default:
                outlist = [.. LogicCore.Graph.OutEdges((TVertex)vc.Vertex!)];
                inlist = [.. LogicCore.Graph.InEdges((TVertex)vc.Vertex!)];
                break;
        }

        var gotSelfLoop = false;
        if (inlist != null)
            foreach (var item in inlist)
            {
                if (gotSelfLoop) continue;
                var ctrl = ControlFactory.CreateEdgeControl(_vertexList[item.Source], vc, item,
                    _svShowEdgeArrows ?? true,
                    isVisibleByDefault);
                InsertEdge(item, ctrl);
                if (item.Source == item.Target) gotSelfLoop = true;
            }

        if (outlist != null)
            foreach (var item in outlist)
            {
                if (gotSelfLoop) continue;
                var ctrl = ControlFactory.CreateEdgeControl(vc, _vertexList[item.Target], item,
                    _svShowEdgeArrows ?? true,
                    isVisibleByDefault);
                InsertEdge(item, ctrl);
                if (item.Source == item.Target) gotSelfLoop = true;
            }

        // Invalidate measure once for the whole GraphArea instead of per-created edge control.
        InvalidateMeasure();

        if (LogicCore.EnableParallelEdges)
            UpdateParallelEdgesData();
    }

    #endregion

    /// <summary>
    /// Update visual appearance for all possible visual edges
    /// </summary>
    /// <param name="performFullUpdate">If True - perform full edge update including all children checks such as pointers & labels. If False - update only edge routing and edge visual</param>
    /// <param name="skipHiddenEdges">If True - skip updating edges that are not visible (useful with viewport culling). Default is true.</param>
    public virtual void UpdateAllEdges(bool performFullUpdate = false, bool skipHiddenEdges = true)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        if (LogicCore.EnableParallelEdges)
            UpdateParallelEdgesData();


        try
        {
            foreach (var ec in _edgesList.Values)
            {
                // OPTIMIZATION: Skip hidden edges when culling is enabled
                if (skipHiddenEdges && !ec.IsVisible)
                    continue;
                ec.InvalidateMeasure();
            }
        }
        finally
        {
            // Single layout update for all edges at once
            InvalidateMeasure();
        }
    }

    #region Batch Update Support

    /// <summary>
    /// Begins a batch update scope where multiple edge updates are batched into a single layout pass.
    /// Use this when updating many edges at once to improve performance.
    /// </summary>
    /// <returns>A disposable scope that triggers layout when disposed.</returns>
    /// <example>
    /// <code>
    /// using (graphArea.BeginBatchUpdate())
    /// {
    ///     foreach (var edge in edges)
    ///         edge.UpdateEdge();
    /// }
    /// </code>
    /// </example>
    public BatchUpdateScope BeginBatchUpdate()
    {
        return new BatchUpdateScope(this, [.. _edgesList.Values]);
    }

    /// <summary>
    /// Begins a deferred position update scope where vertex position changes don't trigger immediate edge updates.
    /// Use this when moving many vertices at once to avoid redundant edge recalculations.
    /// </summary>
    /// <returns>A disposable scope that triggers a single edge update when disposed.</returns>
    public DeferredPositionUpdateScope BeginDeferredPositionUpdate()
    {
        return new DeferredPositionUpdateScope(
            [.. _vertexList.Values],
            () => UpdateAllEdges());
    }

    #endregion

    #endregion
}
