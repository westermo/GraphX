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
    #region Edge & vertex controls operations

    /// <summary>
    /// Returns first vertex that is found under specified coordinates
    /// </summary>
    /// <param name="position">GraphArea coordinate space position</param>
    public override VertexControl? GetVertexControlAt(Point position)
    {
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        foreach (var a in _vertexList.Values)
        {
            var pos = a.GetPosition();
            var rect = new Rect(pos.X, pos.Y, a.Bounds.Width, a.Bounds.Height);
            if (rect.Contains(position))
                return a;
        }

        return null;
    }


    /// <summary>
    /// Returns all existing VertexControls added into the layout as new Array
    /// </summary>
    public override VertexControl[] GetAllVertexControls()
    {
        return [.. _vertexList.Values];
    }

    #region Remove controls

    /// <summary>
    /// Remove all vertices from layout. Optionally can remove vertices from data graph also.
    /// </summary>
    /// <param name="removeVerticesFromDataGraph">Also remove vertices from data graph if possible. Default value is False.</param>
    public void RemoveAllVertices(bool removeVerticesFromDataGraph = false)
    {
        var hasStorage = LogicCore?.AlgorithmStorage != null;
        foreach (var item in _vertexList)
        {
            RemoveVertexInternal(item.Key, false, removeVerticesFromDataGraph);
            if (hasStorage && (item.Key.SkipProcessing != ProcessingOptionEnum.Exclude ||
                               removeVerticesFromDataGraph))
                LogicCore!.AlgorithmStorage.RemoveSingleVertex(item.Key);
        }

        _vertexList.Clear();
    }

    /// <summary>
    /// Remove all edges from layout. Optionaly can remove edges from data graph also.
    /// </summary>
    /// <param name="removeEdgesFromDataGraph">Also remove edges from data graph if possible. Default value is False.</param>
    public void RemoveAllEdges(bool removeEdgesFromDataGraph = false)
    {
        var hasStorage = LogicCore?.AlgorithmStorage != null;
        foreach (var item in _edgesList)
        {
            if (hasStorage && (item.Key.SkipProcessing != ProcessingOptionEnum.Exclude || removeEdgesFromDataGraph))
                LogicCore!.AlgorithmStorage.RemoveSingleEdge(item.Key);
            RemoveEdgeInternal(item.Key, false, removeEdgesFromDataGraph);
        }

        _edgesList.Clear();
    }

    /// <summary>
    /// Remove vertex from layout
    /// </summary>
    /// <param name="vertexData">Vertex data object</param>
    /// <param name="removeVertexFromDataGraph">Also remove vertex from data graph if possible. Default value is False.</param>
    public void RemoveVertex(TVertex vertexData, bool removeVertexFromDataGraph = false)
    {
        RemoveVertexInternal(vertexData, true, removeVertexFromDataGraph);
        var hasStorage = LogicCore?.AlgorithmStorage != null &&
                         (vertexData.SkipProcessing != ProcessingOptionEnum.Exclude || removeVertexFromDataGraph);
        if (hasStorage) LogicCore!.AlgorithmStorage.RemoveSingleVertex(vertexData);
    }

    /// <summary>
    /// Remove vertex and all associated edges from the layout.
    /// </summary>
    /// <param name="vertexData">Vertex data object</param>
    /// <param name="eType">Edge types to remove</param>
    /// <param name="removeEdgesFromDataGraph">Also remove edges from data graph if possible. Default value is True.</param>
    /// <param name="removeVertexFromDataGraph">Also remove vertex from data graph if possible. Default value is True.</param>
    public void RemoveVertexAndEdges(TVertex vertexData, EdgesType eType = EdgesType.All,
        bool removeEdgesFromDataGraph = true, bool removeVertexFromDataGraph = true)
    {
        if (VertexList.TryGetValue(vertexData, out VertexControl? value))
        {
            // OPTIMIZATION: Avoid ToList() allocation by using foreach directly
            var relatedControls = GetRelatedControls(value, GraphControlType.Edge, eType);
            foreach (var a in relatedControls)
            {
                RemoveEdge((TEdge)((EdgeControl)a).Edge!, removeEdgesFromDataGraph);
            }
        }

        RemoveVertex(vertexData, removeVertexFromDataGraph);
    }

    private void RemoveVertexInternal(TVertex? vertexData, bool removeFromList,
        bool removeVertexFromDataGraph = false)
    {
        if (vertexData == null || !_vertexList.TryGetValue(vertexData, out VertexControl? ctrl)) return;
        if (removeFromList)
            _vertexList.Remove(vertexData);
        // Always perform control cleanup (selection state, labels, children removal)
        RemoveVertexInternal(ctrl, removeVertexFromDataGraph);
    }

    private void RemoveVertexInternal(VertexControl ctrl, bool removeVertexFromDataGraph = false)
    {
        // Remove from selection if selected
        if (ctrl.Vertex is TVertex vertex)
        {
            SelectedVertices?.Remove(vertex);
            ctrl.IsSelected = false;
        }

        if (ctrl.VertexLabelControl != null)
        {
            var label = (Control)ctrl.VertexLabelControl;
            Children.Remove(label);
            _generatedVertexLabelControls.Remove(label);
            ctrl.DetachLabel();
        }

        Children.Remove(ctrl);
        if (removeVertexFromDataGraph && LogicCore?.Graph != null &&
            LogicCore.Graph.ContainsVertex((TVertex)ctrl.Vertex!))
            LogicCore.Graph.RemoveVertex((TVertex)ctrl.Vertex!);
        ctrl.Clean();
    }

    /// <summary>
    /// Remove edge from layout
    /// </summary>
    /// <param name="edgeData">Edge data object</param>
    /// <param name="removeEdgeFromDataGraph">Remove edge from data graph if possible. Default value is False.</param>
    public void RemoveEdge(TEdge edgeData, bool removeEdgeFromDataGraph = false)
    {
        RemoveEdgeInternal(edgeData, true, removeEdgeFromDataGraph);
        var hasStorage = LogicCore?.AlgorithmStorage != null &&
                         (edgeData.SkipProcessing != ProcessingOptionEnum.Exclude || removeEdgeFromDataGraph);
        if (hasStorage) LogicCore!.AlgorithmStorage.RemoveSingleEdge(edgeData);
    }

    private void RemoveEdgeInternal(TEdge? edgeData, bool removeFromList, bool removeEdgeFromDataGraph = false)
    {
        if (edgeData == null || !_edgesList.TryGetValue(edgeData, out EdgeControl? ctrl)) return;
        if (removeFromList)
            _edgesList.Remove(edgeData);
        RemoveEdgeInternal(ctrl, removeEdgeFromDataGraph);
    }

    private void RemoveEdgeInternal(EdgeControlBase ctrl, bool removeEdgeFromDataGraph = false)
    {
        foreach (var label in ctrl.EdgeLabelControls)
        {
            if (label is Control control)
                _generatedEdgeLabelControls.Remove(control);
        }
        ctrl.DetachLabels();

        UnregisterBatchedEdge(ctrl);
        Children.Remove(ctrl);
        NotifyBatchedEdgeChanged();
        if (removeEdgeFromDataGraph && LogicCore?.Graph != null && ctrl.Edge is TEdge edge &&
            LogicCore.Graph.ContainsEdge(edge))
            LogicCore.Graph.RemoveEdge(edge);
        ctrl.Clean();
    }

    #endregion

    #region Add controls

    /// <summary>
    /// Add vertex to layout
    /// </summary>
    /// <param name="vertexData">Vertex data object</param>
    /// <param name="vertexControl">Vertex visual control object</param>
    /// <param name="generateLabel">Generate vertex label for this control using VertexLabelFactory</param>
    public void AddVertex(TVertex vertexData, VertexControl? vertexControl, bool generateLabel = false)
    {
        if (AutoAssignMissingDataId && vertexData.ID == -1)
            vertexData.ID = GetNextUniqueId(true);
        InternalAddVertex(vertexData, vertexControl);
        if (EnableVisualPropsApply && vertexControl != null)
            ReapplySingleVertexVisualProperties(vertexControl);
        if (generateLabel && VertexLabelFactory != null)
            GenerateVertexLabel(vertexControl!);
        var hasStorage = LogicCore?.AlgorithmStorage != null &&
                         vertexData.SkipProcessing != ProcessingOptionEnum.Exclude;
        if (!hasStorage) return;
        var pos = vertexControl!.GetPosition(true);
        LogicCore!.AlgorithmStorage.AddSingleVertex(vertexData, pos.ToGraphX(),
            new Rect(pos, new Size(vertexControl.Bounds.Width, vertexControl.Bounds.Width)).ToGraphX());
    }


    /// <summary>
    /// Usability extension method.
    /// Add data vertex to graph and vertex control to layout. LogicCore::Graph should be assigned or exception will be thrown.
    /// </summary>
    /// <param name="vertexData">Vertex data object</param>
    /// <param name="vertexControl">Vertex visual control object</param>
    /// <param name="generateLabel">Generate vertex label for this control using VertexLabelFactory</param>
    public void AddVertexAndData(TVertex vertexData, VertexControl vertexControl, bool generateLabel = false)
    {
        if (LogicCore?.Graph == null)
            throw new GX_InvalidDataException(
                "LogicCore or its graph hasn't been assigned. Can't add data vertex!");
        LogicCore.Graph.AddVertex(vertexData);
        AddVertex(vertexData, vertexControl, generateLabel);
    }

    protected void InternalAddVertex(TVertex? vertexData, VertexControl? vertexControl)
    {
        if (vertexControl == null || vertexData == null) return;
        vertexControl.RootArea = this;
        if (!_vertexList.TryAdd(vertexData, vertexControl))
            throw new GX_InvalidDataException(
                "AddVertex() -> Vertex with the same data has already been added to layout!");
        Children.Add(vertexControl);
    }

    /// <summary>
    /// Add an edge to layout. Edge is added into the end of the visual tree causing it to be rendered above all vertices.
    /// </summary>
    /// <param name="edgeData">Edge data object</param>
    /// <param name="edgeControl">Edge visual control</param>
    /// <param name="generateLabel">Generate edge label for this control using EdgeLabelFactory</param>
    public void AddEdge(TEdge edgeData, EdgeControl? edgeControl, bool generateLabel = false)
    {
        if (AutoAssignMissingDataId && edgeData.ID == -1)
            edgeData.ID = GetNextUniqueId(false);
        InternalAddEdge(edgeData, edgeControl);
        if (EnableVisualPropsApply && edgeControl != null)
            ReapplySingleEdgeVisualProperties(edgeControl);
        if (generateLabel && EdgeLabelFactory != null)
            GenerateEdgeLabel(edgeControl!);
    }

    /// <summary>
    /// Usability extension method.
    /// Add data edge to graph and edge to layout. LogicCore::Graph should be assigned or exception will be thrown.
    /// </summary>
    /// <param name="edgeData">Edge data object</param>
    /// <param name="edgeControl">Edge visual control</param>
    /// <param name="generateLabel">Generate edge label for this control using EdgeLabelFactory</param>
    public void AddEdgeAndData(TEdge edgeData, EdgeControl edgeControl, bool generateLabel = false)
    {
        if (LogicCore?.Graph == null)
            throw new GX_InvalidDataException("LogicCore or its graph hasn't been assigned. Can't add data edge!");
        LogicCore.Graph.AddEdge(edgeData);
        AddEdge(edgeData, edgeControl, generateLabel);
    }

    protected void InternalAddEdge(TEdge? edgeData, EdgeControl? edgeControl)
    {
        if (edgeControl == null || edgeData == null) return;
        if (_edgesList.ContainsKey(edgeData))
            throw new GX_InvalidDataException(
                "AddEdge() -> An edge with the same data has already been added to layout!");
        edgeControl.RootArea = this;
        _edgesList.Add(edgeData, edgeControl);
        Children.Add(edgeControl);
        RegisterBatchedEdge(edgeControl);
    }

    /// <summary>
    /// Insert an edge to layout at specified position. By default, edge is inserted into the begining of the visual tree causing it to be rendered below all of the vertices.
    /// </summary>
    /// <param name="edgeData">Edge data object</param>
    /// <param name="edgeControl">Edge visual control</param>
    /// <param name="num">Insert position</param>
    /// <param name="generateLabel">Generate edge label for this control using EdgeLabelFactory</param>
    public void InsertEdge(TEdge edgeData, EdgeControl? edgeControl, int num = 0, bool generateLabel = false)
    {
        if (AutoAssignMissingDataId && edgeData.ID == -1)
            edgeData.ID = GetNextUniqueId(false);
        InternalInsertEdge(edgeData, edgeControl, num);
        if (EnableVisualPropsApply && edgeControl != null)
            ReapplySingleEdgeVisualProperties(edgeControl);
        if (generateLabel && EdgeLabelFactory != null)
            GenerateEdgeLabel(edgeControl!);
    }

    /// <summary>
    /// Usability extension method.
    /// Insert an edge to layout at specified position and add data edge. By default, edge is inserted into the begining of the visual tree causing it to be rendered below all of the vertices.
    /// LogicCore::Graph should be assigned or exception will be thrown.
    /// </summary>
    /// <param name="edgeData">Edge data object</param>
    /// <param name="edgeControl">Edge visual control</param>
    /// <param name="num">Insert position</param>
    /// <param name="generateLabel">Generate edge label for this control using EdgeLabelFactory</param>
    public void InsertEdgeAndData(TEdge edgeData, EdgeControl edgeControl, int num = 0, bool generateLabel = false)
    {
        if (LogicCore?.Graph == null)
            throw new GX_InvalidDataException("LogicCore or its graph hasn't been assigned. Can't add data edge!");
        LogicCore.Graph.AddEdge(edgeData);
        InsertEdge(edgeData, edgeControl, num, generateLabel);
    }

    protected void InternalInsertEdge(TEdge? edgeData, EdgeControl? edgeControl, int num = 0)
    {
        if (edgeControl == null || edgeData == null) return;
        if (_edgesList.ContainsKey(edgeData))
            throw new GX_InvalidDataException("AddEdge() -> An edge with the same data has already been added!");
        edgeControl.RootArea = this;
        _edgesList.Add(edgeData, edgeControl);
        try
        {
            if (ControlsDrawOrder == ControlDrawOrder.VerticesOnTop || num != 0)
                Children.Insert(num, edgeControl);
            else Children.Add(edgeControl);
            RegisterBatchedEdge(edgeControl);
        }
        catch (Exception ex)
        {
            throw new GX_GeneralException(ex.Message + ". Probably you have an error in edge template.", ex);
        }
    }

    #endregion

    #endregion

    #region Automatic data ID storage and resolving

    private GraphDataIdAllocator? _dataIds;
    private Func<bool, int>? _nextUniqueIdFactory;

    /// <summary>
    /// Shared ID allocator backed by <see cref="DataIdsCollection"/> and <see cref="EdgeDataIdsCollection"/>.
    /// </summary>
    private GraphDataIdAllocator DataIds => _dataIds ??= new GraphDataIdAllocator(DataIdsCollection, EdgeDataIdsCollection);

    /// <summary>
    /// Cached delegate to the overridable <see cref="GetNextUniqueId"/> hook, used when resolving missing IDs.
    /// </summary>
    private Func<bool, int> NextUniqueIdFactory => _nextUniqueIdFactory ??= GetNextUniqueId;

    protected virtual int GetNextUniqueId(bool isVertex) => DataIds.NextId(isVertex);

    protected readonly HashSet<long> DataIdsCollection = [];
    protected readonly HashSet<long> EdgeDataIdsCollection = [];

    #endregion
}
