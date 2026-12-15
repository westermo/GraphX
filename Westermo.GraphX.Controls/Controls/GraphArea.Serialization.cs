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
                Position = item.Value.GetPositionGraphX(),
                Data = item.Key,
                IsVisible = item.Value.Visibility == Visibility.Visible,
                HasLabel = item.Value.VertexLabelControl != null
            });
            if (item.Key.ID == -1)
                throw new GX_InvalidDataException(
                    "ExtractSerializationData() -> All vertex datas must have positive unique ID!");
        }

        foreach (var item in EdgesList)
        {
            // item.Key.RoutingPoints = new Point[] { new Point(0, 123), new Point(12, 12), new Point(10, 234.5) };
            dlist.Add(new GraphSerializationData
            {
                Position = new Measure.Point(),
                Data = item.Key,
                IsVisible = item.Value.Visibility == Visibility.Visible,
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
                ctrl.Visibility = item.IsVisible ? Visibility.Visible : Visibility.Collapsed;
                ctrl.SetPosition(item.Position.X, item.Position.Y);
                AddVertex(vertexdata, ctrl);
                LogicCore.Graph.AddVertex(vertexdata);
                ctrl.ApplyTemplate();
                if (item.HasLabel)
                    GenerateVertexLabel(ctrl);
            }

        var elist = graphSerializationDatas.Where(a => a.Data is TEdge);

        foreach (var item in elist)
        {
            var edgedata = (TEdge)item.Data;
            if (edgedata == null) continue;
            var sourceid = edgedata.Source.ID;
            var targetid = edgedata.Target.ID;
            var datasource = _vertexlist.Keys.FirstOrDefault(a => a.ID == sourceid);
            var datatarget = _vertexlist.Keys.FirstOrDefault(a => a.ID == targetid);

            edgedata.Source = datasource!;
            edgedata.Target = datatarget!;

            if (datasource == null || datatarget == null)
                throw new GX_SerializationException(
                    "DeserializeFromFile() -> Serialization logic is broken! Vertex not found. All vertices must be processed before edges!");
            var ecc = ControlFactory.CreateEdgeControl(_vertexlist[datasource], _vertexlist[datatarget], edgedata,
                true, item.IsVisible ? Visibility.Visible : Visibility.Collapsed);
            InsertEdge(edgedata, ecc);
            LogicCore.Graph.AddEdge(edgedata);
            if (item.HasLabel)
                GenerateEdgeLabel(ecc);
        }

        if (AutoAssignMissingDataId)
            AutoresolveIds(true);

        //update edge layout and shapes manually
        //to correctly draw arrows in any case except they are manually disabled
        UpdateLayout();
        foreach (var item in EdgesList.Values)
            item.OnApplyTemplate();

        RestoreAlgorithmStorage();
    }

    private void RestoreAlgorithmStorage()
    {
        var vSizes = GetVertexSizesAndPositions(out IDictionary<TVertex, Measure.Point> vPositions);
        LogicCore!.GenerateAlgorithmStorage(vSizes, vPositions);
    }

    #endregion
}
