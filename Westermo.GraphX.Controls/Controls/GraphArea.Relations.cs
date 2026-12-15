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
using Westermo.GraphX.Controls.Core;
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
        var graph = GetGraphForRelatedControls(ctrl, nameof(GetRelatedVertexControls));
        var list = new List<IGraphControl>();
        switch (ctrl)
        {
            case VertexControl vc:
                GraphRelations.CollectNeighbourControls(graph, (TVertex)vc.Vertex!, edgesType, _vertexlist, list);
                break;
            case EdgeControl ec:
                GraphRelations.CollectEndpointControls((TEdge)ec.Edge!, _vertexlist, list);
                break;
        }

        return list;
    }

    public override List<IGraphControl> GetRelatedEdgeControls(IGraphControl ctrl,
        EdgesType edgesType = EdgesType.All)
    {
        var graph = GetGraphForRelatedControls(ctrl, nameof(GetRelatedEdgeControls));
        var list = new List<IGraphControl>();
        if (ctrl is VertexControl vc)
            GraphRelations.CollectEdgeControls(graph, (TVertex)vc.Vertex!, edgesType, _edgeslist, list);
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
        var graph = GetGraphForRelatedControls(ctrl, nameof(GetRelatedControls));
        var list = new List<IGraphControl>();
        switch (ctrl)
        {
            case VertexControl vc:
                GraphRelations.CollectRelatedControls(graph, (TVertex)vc.Vertex!, resultType, edgesType,
                    _vertexlist, _edgeslist, list);
                break;
            case EdgeControl ec when resultType != GraphControlType.Edge:
                GraphRelations.CollectEndpointControls((TEdge)ec.Edge!, _vertexlist, list);
                break;
        }

        return list;
    }

    /// <summary>
    /// Validates the arguments shared by the GetRelated* methods and returns the data graph to query.
    /// </summary>
    private TGraph GetGraphForRelatedControls(IGraphControl ctrl, string methodName)
    {
        if (ctrl == null)
            throw new GX_InvalidDataException("Supplied ctrl value is null!");
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        return LogicCore.Graph ?? throw new InvalidOperationException(
            $"LogicCore.Graph property not set while using {methodName} method!");
    }

    #endregion
}
