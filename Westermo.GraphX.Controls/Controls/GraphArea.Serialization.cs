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
    #region Serialization support

    /// <summary>
    /// Obtain graph layout data, which can then be used with a serializer.
    /// </summary>
    /// <exception cref="GX_InvalidDataException">Occurs when LogicCore or object Id isn't set</exception>
    public virtual List<GraphSerializationData> ExtractSerializationData()
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        if (AutoAssignMissingDataId)
            AutoresolveIds(true);

        // Vertices are always serialized first so they can be restored before the edges referencing them.
        return GraphSerialization.Extract(_vertexlist, _edgeslist, default(SerializationAccessor));
    }

    /// <summary>
    /// Rebuilds the graph layout from serialization data.
    /// </summary>
    /// <param name="data">The serialization data</param>
    /// <exception cref="GX_InvalidDataException">Occurs when LogicCore isn't set</exception>
    /// <exception cref="GX_SerializationException">Occurs when edge source or target isn't set</exception>
    public virtual void RebuildFromSerializationData(IEnumerable<GraphSerializationData> data)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        RemoveAllEdges();
        RemoveAllVertices();

        if (LogicCore.Graph == null) LogicCore.Graph = Activator.CreateInstance<TGraph>();
        else LogicCore.Graph.Clear();

        GraphSerialization.Rebuild<TVertex, TEdge, RebuildTarget>(data, new RebuildTarget(this));

        if (AutoAssignMissingDataId)
            AutoresolveIds(true);

        //update edge layout and shapes manually
        //to correctly draw arrows in any case except they are manually disabled
        UpdateLayout();
        foreach (var item in _edgeslist.Values)
            item.OnApplyTemplate();

        RestoreAlgorithmStorage();
    }

    /// <summary>
    /// Reads the serializable visual state of vertex and edge controls.
    /// </summary>
    private readonly struct SerializationAccessor : IGraphSerializationAccessor<VertexControl, EdgeControl>
    {
        public Measure.Point GetVertexPosition(VertexControl control) => control.GetPositionGraphX();
        public bool IsVertexVisible(VertexControl control) => control.Visibility == Visibility.Visible;
        public bool VertexHasLabel(VertexControl control) => control.VertexLabelControl != null;
        public bool IsEdgeVisible(EdgeControl control) => control.Visibility == Visibility.Visible;
        public bool EdgeHasLabel(EdgeControl control) => control.EdgeLabelControls.Count > 0;
    }

    /// <summary>
    /// Creates the vertex and edge controls for restored data objects and adds the data to the graph.
    /// </summary>
    private readonly struct RebuildTarget : IGraphRebuildTarget<TVertex, TEdge>
    {
        private readonly GraphArea<TVertex, TEdge, TGraph> _area;

        public RebuildTarget(GraphArea<TVertex, TEdge, TGraph> area) => _area = area;

        public void AddVertex(GraphSerializationData item, TVertex vertex)
        {
            var ctrl = _area.ControlFactory.CreateVertexControl(vertex);
            ctrl.Visibility = item.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            ctrl.SetPosition(item.Position.X, item.Position.Y);
            _area.AddVertex(vertex, ctrl);
            _area.LogicCore!.Graph.AddVertex(vertex);
            ctrl.ApplyTemplate();
            if (item.HasLabel)
                _area.GenerateVertexLabel(ctrl);
        }

        public void AddEdge(GraphSerializationData item, TEdge edge)
        {
            var ctrl = _area.ControlFactory.CreateEdgeControl(_area._vertexlist[edge.Source], _area._vertexlist[edge.Target],
                edge, true, item.IsVisible ? Visibility.Visible : Visibility.Collapsed);
            _area.InsertEdge(edge, ctrl);
            _area.LogicCore!.Graph.AddEdge(edge);
            if (item.HasLabel)
                _area.GenerateEdgeLabel(ctrl);
        }
    }

    private void RestoreAlgorithmStorage()
    {
        var vSizes = GetVertexSizesAndPositions(out IDictionary<TVertex, Measure.Point> vPositions);
        LogicCore!.GenerateAlgorithmStorage(vSizes, vPositions);
    }

    #endregion
}
