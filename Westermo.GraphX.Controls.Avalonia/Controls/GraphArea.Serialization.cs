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
        return GraphSerialization.Extract(_vertexList, _edgesList, default(SerializationAccessor));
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

        RestoreAlgorithmStorage();
    }

    /// <summary>
    /// Reads the serializable visual state of vertex and edge controls.
    /// </summary>
    private readonly struct SerializationAccessor : IGraphSerializationAccessor<VertexControl, EdgeControl>
    {
        public Measure.Point GetVertexPosition(VertexControl control) => control.GetPosition().ToGraphX();
        public bool IsVertexVisible(VertexControl control) => control.IsVisible;
        public bool VertexHasLabel(VertexControl control) => control.VertexLabelControl != null;
        public bool IsEdgeVisible(EdgeControl control) => control.IsVisible;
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
            ctrl.IsVisible = item.IsVisible;
            ctrl.SetPosition(item.Position.X, item.Position.Y);
            _area.AddVertex(vertex, ctrl);
            _area.LogicCore!.Graph.AddVertex(vertex);
            ctrl.ApplyTemplate();
            if (item.HasLabel)
                _area.GenerateVertexLabel(ctrl);
        }

        public void AddEdge(GraphSerializationData item, TEdge edge)
        {
            var ctrl = _area.ControlFactory.CreateEdgeControl(_area._vertexList[edge.Source], _area._vertexList[edge.Target],
                edge, true, item.IsVisible);
            _area.InsertEdge(edge, ctrl);
            _area.LogicCore!.Graph.AddEdge(edge);
            if (item.HasLabel)
                _area.GenerateEdgeLabel(ctrl);
        }
    }

    private void RestoreAlgorithmStorage()
    {
        var vSizes = GetVertexSizesAndPositions(out var vPositions);
        LogicCore!.GenerateAlgorithmStorage(vSizes.ToDictionary(s => s.Key, s => s.Value.ToGraphX()),
            vPositions.ToDictionary(s => s.Key, s => s.Value.ToGraphX()));
    }

    #endregion
}
