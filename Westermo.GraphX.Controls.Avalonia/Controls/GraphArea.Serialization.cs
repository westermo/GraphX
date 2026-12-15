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

        var dlist = new List<GraphSerializationData>();
        foreach (var item in VertexList) //ALWAYS serialize vertices first
        {
            dlist.Add(new GraphSerializationData
            {
                Position = item.Value.GetPosition().ToGraphX(),
                Data = item.Key,
                IsVisible = item.Value.IsVisible,
                HasLabel = item.Value.VertexLabelControl != null
            });
            if (item.Key.ID == -1)
                throw new GX_InvalidDataException(
                    "ExtractSerializationData() -> All vertex datas must have positive unique ID!");
        }

        foreach (var item in EdgesList)
        {
            dlist.Add(new GraphSerializationData
            {
                Position = new Measure.Point(),
                Data = item.Key,
                IsVisible = item.Value.IsVisible,
                HasLabel = item.Value.EdgeLabelControls.Count > 0
            });
            if (item.Key.ID == -1)
                throw new GX_InvalidDataException(
                    "ExtractSerializationData() -> All edge datas must have positive unique ID!");
        }

        return dlist;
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

        var graphSerializationDatas = data as GraphSerializationData[] ?? [.. data];
        var vlist = graphSerializationDatas.Where(a => a.Data is TVertex);
        foreach (var item in vlist)
        {
            var vertexdata = (TVertex)item.Data;
            var ctrl = ControlFactory.CreateVertexControl(vertexdata);
            ctrl.IsVisible = item.IsVisible;
            ctrl.SetPosition(item.Position.X, item.Position.Y);
            AddVertex(vertexdata, ctrl);
            LogicCore.Graph.AddVertex(vertexdata);
            ctrl.ApplyTemplate();
            if (item.HasLabel)
                GenerateVertexLabel(ctrl);
        }

        var edgeList = graphSerializationDatas.Where(a => a.Data is TEdge);

        // Build an ID -> vertex lookup once, instead of a per-edge O(vertices) FirstOrDefault scan.
        var vertexById = new Dictionary<long, TVertex>(_vertexList.Count);
        foreach (var v in _vertexList.Keys)
            vertexById[v.ID] = v;

        foreach (var item in edgeList)
        {
            var edgeData = (TEdge)item.Data;
            if (edgeData == null) continue;
            var sourceId = edgeData.Source.ID;
            var targetId = edgeData.Target.ID;
            vertexById.TryGetValue(sourceId, out var dataSource);
            vertexById.TryGetValue(targetId, out var dataTarget);

            edgeData.Source = dataSource!;
            edgeData.Target = dataTarget!;

            if (dataSource == null || dataTarget == null)
                throw new GX_SerializationException(
                    "DeserializeFromFile() -> Serialization logic is broken! Vertex not found. All vertices must be processed before edges!");
            var ecc = ControlFactory.CreateEdgeControl(_vertexList[dataSource], _vertexList[dataTarget], edgeData,
                true, item.IsVisible);
            InsertEdge(edgeData, ecc);
            LogicCore.Graph.AddEdge(edgeData);
            if (item.HasLabel)
                GenerateEdgeLabel(ecc);
        }

        if (AutoAssignMissingDataId)
            AutoresolveIds(true);

        //update edge layout and shapes manually
        //to correctly draw arrows in any case except they are manually disabled
        UpdateLayout();

        RestoreAlgorithmStorage();
    }

    private void RestoreAlgorithmStorage()
    {
        var vSizes = GetVertexSizesAndPositions(out var vPositions);
        LogicCore!.GenerateAlgorithmStorage(vSizes.ToDictionary(s => s.Key, s => s.Value.ToGraphX()),
            vPositions.ToDictionary(s => s.Key, s => s.Value.ToGraphX()));
    }

    #endregion
}
