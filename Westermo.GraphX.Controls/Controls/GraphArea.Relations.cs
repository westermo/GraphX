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
    #region GetRelatedControls

    public override List<IGraphControl> GetRelatedVertexControls(IGraphControl ctrl,
        EdgesType edgesType = EdgesType.All)
    {
        if (ctrl == null)
            throw new GX_InvalidDataException("Supplied ctrl value is null!");
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        if (LogicCore.Graph == null)
        {
            throw new InvalidOperationException(
                "LogicCore.Graph property not set while using GetRelatedVertexControls method!");
        }

            var list = new List<IGraphControl>();
            if (ctrl is VertexControl vc)
            {
                var vData = (TVertex)vc.Vertex!;
                var vList = new List<TVertex>();
                switch (edgesType)
                {
                    case EdgesType.All:
                        vList = [.. LogicCore.Graph.GetNeighbours(vData)];
                        break;
                    case EdgesType.In:
                        vList = [.. LogicCore.Graph.GetInNeighbours(vData)];
                        break;
                    case EdgesType.Out:
                        vList = [.. LogicCore.Graph.GetOutNeighbours(vData)];
                        break;
                }

            // Iterate the (typically small) neighbour list directly and look each up,
            // instead of scanning the whole VertexList for membership in vList.
            foreach (var neighbour in vList)
            {
                if (_vertexlist.TryGetValue(neighbour, out var neighbourCtrl))
                    list.Add(neighbourCtrl);
            }
        }

        if (ctrl is not EdgeControl ec) return list;

        var edge = (TEdge)ec.Edge!;
        if (edge.Target != null && _vertexlist.TryGetValue(edge.Target, out var value))
        {
            list.Add(value);
        }

        if (edge.Source != null && _vertexlist.TryGetValue(edge.Source, out var val))
        {
            list.Add(val);
        }

        return list;
    }

    public override List<IGraphControl> GetRelatedEdgeControls(IGraphControl ctrl,
        EdgesType edgesType = EdgesType.All)
    {
        if (ctrl == null)
            throw new GX_InvalidDataException("Supplied ctrl value is null!");
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        if (LogicCore.Graph == null)
        {
            throw new InvalidOperationException(
                "LogicCore.Graph property not set while using GetRelatedEdgeControls method!");
        }

            var list = new List<IGraphControl>();
            if (ctrl is EdgeControl) return list;
            if (ctrl is VertexControl vc)
            {
                var vData = (TVertex)vc.Vertex!;
                var eList = new List<TEdge>();
                switch (edgesType)
                {
                    case EdgesType.All:
                        eList = [.. LogicCore.Graph.GetAllEdges(vData)];
                        break;
                    case EdgesType.In:
                        eList = [.. LogicCore.Graph.GetInEdges(vData)];
                        break;
                    case EdgesType.Out:
                        eList = [.. LogicCore.Graph.GetOutEdges(vData)];
                        break;
                }

            // Iterate the (typically small) edge list directly and look each up,
            // instead of scanning the whole EdgesList for membership in eList.
            HashSet<TEdge>? seenSelfLoops = null;
            foreach (var e in eList)
            {
                if (!_edgeslist.TryGetValue(e, out var edgeCtrl)) continue;
                // GetAllEdges includes a self-loop in both its incoming and outgoing lists.
                if (edgesType == EdgesType.All && EqualityComparer<TVertex>.Default.Equals(e.Source, e.Target)
                                               && !(seenSelfLoops ??= []).Add(e))
                    continue;
                list.Add(edgeCtrl);
            }
        }

        return list;
    }

    /// <summary>
    /// Get controls related to specified control
    /// </summary>
    /// <param name="ctrl">Original control</param>
    /// <param name="resultType">Type of resulting related controls</param>
    /// <param name="edgesType">Optional edge controls type</param>
    public override List<IGraphControl> GetRelatedControls(IGraphControl ctrl,
        GraphControlType resultType = GraphControlType.VertexAndEdge, EdgesType edgesType = EdgesType.Out)
    {
        if (ctrl == null)
            throw new GX_InvalidDataException("Supplied ctrl value is null!");
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        if (LogicCore.Graph == null)
        {
            throw new InvalidOperationException(
                "LogicCore.Graph property not set while using GetRelatedControls method!");
        }

        var list = new List<IGraphControl>();
        if (ctrl is VertexControl vc)
        {
            IEnumerable<TEdge>? edgesInList = null;
            IEnumerable<TEdge>? edgesOutList = null;
            if (edgesType is EdgesType.In or EdgesType.All)
                LogicCore.Graph.TryGetInEdges((TVertex)vc.Vertex!, out edgesInList);

            if (edgesType is EdgesType.Out or EdgesType.All)
                LogicCore.Graph.TryGetOutEdges((TVertex)vc.Vertex!, out edgesOutList);

            if (resultType is GraphControlType.Edge or GraphControlType.VertexAndEdge)
            {
                if (edgesInList != null)
                    foreach (var item in edgesInList)
                        if (_edgeslist.TryGetValue(item, out var inEdgeCtrl))
                            list.Add(inEdgeCtrl);
                if (edgesOutList != null)
                    foreach (var item in edgesOutList)
                        if (_edgeslist.TryGetValue(item, out var outEdgeCtrl))
                            list.Add(outEdgeCtrl);
            }

            if (resultType != GraphControlType.Vertex && resultType != GraphControlType.VertexAndEdge) return list;

            if (edgesInList != null)
                foreach (var item in edgesInList)
                    if (_vertexlist.TryGetValue(item.Source, out var sourceCtrl))
                        list.Add(sourceCtrl);
            if (edgesOutList != null)
                foreach (var item in edgesOutList)
                    if (_vertexlist.TryGetValue(item.Target, out var targetCtrl))
                        list.Add(targetCtrl);
            return list;
        }

        if (ctrl is not EdgeControl ec) return list;
        var edge = (TEdge)ec.Edge!;
        if (resultType == GraphControlType.Edge) return list;
        if (_vertexlist.TryGetValue(edge.Target, out VertexControl? value)) list.Add(value);
        if (_vertexlist.TryGetValue(edge.Source, out VertexControl? value1)) list.Add(value1);
        return list;
    }

    #endregion
}
