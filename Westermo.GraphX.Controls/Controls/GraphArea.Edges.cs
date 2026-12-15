using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ComponentModel;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Threading;
using Point = System.Windows.Point;
using USize = System.Windows.Size;
using Brushes = System.Windows.Media.Brushes;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Westermo.GraphX.Common.Enums;
using Westermo.GraphX.Common.Exceptions;
using Westermo.GraphX.Common.Interfaces;
using Westermo.GraphX.Common.Models;
using Westermo.GraphX.Controls.Models;
using Westermo.GraphX.Common;
using QuikGraph;
using Rect = Westermo.GraphX.Measure.Rect;
using Size = Westermo.GraphX.Measure.Size;

namespace Westermo.GraphX.Controls;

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
            vertexDataNeedUpdate ? vc.GetPositionGraphX() : null,
            vertexDataNeedUpdate ? new Size(vc.ActualWidth, vc.ActualHeight) : null);
    }

    #endregion

    #region GenerateAllEdges()

    protected virtual void GenerateAllEdgesInternal(Visibility defaultVisibility = Visibility.Visible)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        RemoveAllEdges();

        AutoresolveEdgeIds();

        foreach (var item in LogicCore.Graph.Edges)
        {
            if (item.Source == null || item.Target == null) continue;
            if (!_vertexlist.ContainsKey(item.Source) || !_vertexlist.ContainsKey(item.Target)) continue;
            var edgectrl = ControlFactory.CreateEdgeControl(_vertexlist[item.Source], _vertexlist[item.Target],
                item, _svShowEdgeArrows ?? true, defaultVisibility);
            InternalInsertEdge(item, edgectrl);
            //setup path
        }

        if (LogicCore.EnableParallelEdges)
            UpdateParallelEdgesData();

        foreach (var item in _edgeslist)
        {
            item.Value.PrepareEdgePath();
        }

        GenerateEdgeLabels();
    }

    /// <summary>
    /// Generates all possible valid edges for Graph vertexes
    /// </summary>
    /// <param name="defaultVisibility">Default edge visibility on layout</param>
    /// <param name="updateLayout">Ensures that layout is properly updated before edges calculation. If you are sure that it is already updated you can set this param to False to increase performance. </param>
    public virtual void GenerateAllEdges(Visibility defaultVisibility = Visibility.Visible,
        bool updateLayout = true)
    {
        if (updateLayout) UpdateLayout();
        GenerateAllEdgesInternal(defaultVisibility);
    }

    /// <summary>
    /// Update parallel edges information. Only needed to be run when edges has been added manualy and has to track parallel ones.
    /// Essentialy refreshes EdgeControl::IsParallel property
    /// </summary>
    /// <param name="edgeList">Optonal parameter. Specifies initial list of edges. If null then all edges are parsed. Default value is Null.</param>
    public virtual void UpdateParallelEdgesData(Dictionary<TEdge, EdgeControl>? edgeList = null)
    {
        edgeList ??= _edgeslist;

        //clear IsParallel flag
        foreach (var edge in edgeList.Values)
            edge.IsParallel = false;

        // Group edges together that share the same source and target. Edges that have both a source and target connection point defined are excluded. Self
        // looped edges are excluded. Edges marked with CanBeParallel == false are excluded. Edges with a connection point are pushed to the end of the group
        // and will be marked as parallel, but their offsets end up overridden during rendering.
        var edgeGroups = new Dictionary<(long, long), List<KeyValuePair<TEdge, EdgeControl>>>();
        foreach (var edge in edgeList)
        {
            if (!edge.Value.CanBeParallel || edge.Key.IsSelfLoop) continue;
            if (edge.Key is { SourceConnectionPointId: not null, TargetConnectionPointId: not null }) continue;

            var sourceId = edge.Key.Source.ID;
            var targetId = edge.Key.Target.ID;
            var key = sourceId < targetId ? (sourceId, targetId) : (targetId, sourceId);
            if (!edgeGroups.TryGetValue(key, out var group))
                edgeGroups[key] = group = [];
            group.Add(edge);
        }

        var withConnectionPoints = new List<KeyValuePair<TEdge, EdgeControl>>();
        foreach (var list in edgeGroups.Values)
        {
            // Stable partition: edges without connection points first, preserving their relative order.
            var countWithoutCp = 0;
            withConnectionPoints.Clear();
            for (var i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e.Key.SourceConnectionPointId.HasValue || e.Key.TargetConnectionPointId.HasValue)
                    withConnectionPoints.Add(e);
                else
                    list[countWithoutCp++] = e;
            }
            for (var i = 0; i < withConnectionPoints.Count; i++)
                list[countWithoutCp + i] = withConnectionPoints[i];

            var first = list[0];

            // Alternate sides with each step
            var viceversa = 1;
            // Check if total number of edges without connection points is even or not
            var even = countWithoutCp % 2 == 0;
            // For even numbers of edges, initial offset is a half step from the center
            var initialOffset = even ? LogicCore!.ParallelEdgeDistance / 2 : 0;

            for (var i = 0; i < list.Count; i++)
            {
                var kvp = list[i];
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

                //change trigger to opposite
                viceversa = -viceversa;
            }
        }
    }

    #endregion

    #region GenerateEdgesForVertex()

    /// <summary>
    /// Generates and displays edges for specified vertex
    /// </summary>
    /// <param name="vc">Vertex control</param>
    /// <param name="edgeType">Type of edges to display</param>
    /// <param name="defaultVisibility">Default edge visibility on layout</param>
    public override void GenerateEdgesForVertex(VertexControl vc, EdgesType edgeType,
        Visibility defaultVisibility = Visibility.Visible)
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
                var ctrl = ControlFactory.CreateEdgeControl(_vertexlist[item.Source], vc, item,
                    _svShowEdgeArrows ?? true,
                    defaultVisibility);
                InsertEdge(item, ctrl);
                ctrl.PrepareEdgePath();
                if (item.Source == item.Target) gotSelfLoop = true;
            }

        if (outlist != null)
            foreach (var item in outlist)
            {
                if (gotSelfLoop) continue;
                var ctrl = ControlFactory.CreateEdgeControl(vc, _vertexlist[item.Target], item,
                    _svShowEdgeArrows ?? true,
                    defaultVisibility);
                InsertEdge(item, ctrl);
                ctrl.PrepareEdgePath();
                if (item.Source == item.Target) gotSelfLoop = true;
            }
    }

    #endregion

    /// <summary>
    /// Update visual appearance for all possible visual edges
    /// </summary>
    /// <param name="performFullUpdate">If True - perform full edge update including all children checks such as pointers & labels. If False - update only edge routing and edge visual</param>
    public virtual void UpdateAllEdges(bool performFullUpdate = false)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        if (LogicCore.EnableParallelEdges)
            UpdateParallelEdgesData();

        foreach (var ec in _edgeslist.Values)
        {
            if (!performFullUpdate) ec.UpdateEdgeRendering();
            else ec.UpdateEdge();
        }
    }

    #endregion
}
