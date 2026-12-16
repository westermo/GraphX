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
using Westermo.GraphX.Controls.Core;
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
        (_parallelEdgeLayout ??= new ParallelEdgeLayout<TVertex, TEdge, EdgeControl>())
            .Update(edgeList ?? _edgesList, LogicCore?.ParallelEdgeDistance ?? 0, default(ParallelEdgeAccessor));
    }

    private ParallelEdgeLayout<TVertex, TEdge, EdgeControl>? _parallelEdgeLayout;

    /// <summary>
    /// Applies parallel edge state to edge controls. IsParallel/ParallelEdgeOffset are plain properties with no
    /// change notification, so an edge whose state actually changes is explicitly told to re-measure - otherwise it
    /// keeps rendering at its previous (possibly overlapping) offset until something unrelated invalidates it.
    /// </summary>
    private readonly struct ParallelEdgeAccessor : IParallelEdgeAccessor<EdgeControl>
    {
        public bool CanBeParallel(EdgeControl view) => view.CanBeParallel;

        public bool MarkSingleEdgesParallel => false;

        public void ClearParallel(EdgeControl view)
        {
            if (!view.IsParallel) return;
            view.IsParallel = false;
            view.InvalidateMeasure();
        }

        public void SetParallel(EdgeControl view, int offset)
        {
            if (view.IsParallel && view.ParallelEdgeOffset == offset) return;
            view.IsParallel = true;
            view.ParallelEdgeOffset = offset;
            view.InvalidateMeasure();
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
