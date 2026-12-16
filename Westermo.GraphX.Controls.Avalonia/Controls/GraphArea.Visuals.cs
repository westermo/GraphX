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
    #region Methods for EDGE and VERTEX properties set

    protected void ReapplyVertexVisualProperties()
    {
        foreach (var item in VertexList.Values)
            ReapplySingleVertexVisualProperties(item);
    }

    protected void ReapplySingleVertexVisualProperties(VertexControl item)
    {
        if (_svVerticesDragEnabled != null) DragBehaviour.SetIsDragEnabled(item, _svVerticesDragEnabled.Value);
        if (_svVerticesDragUpdateEdges != null)
            DragBehaviour.SetUpdateEdgesOnMove(item, _svVerticesDragUpdateEdges.Value);
        if (_svVertexShape != null) item.VertexShape = _svVertexShape.Value;
        if (_svVertexLabelShow != null) item.ShowLabel = _svVertexLabelShow.Value;
        CustomReapplySingleVertexVisualProperties(item);
    }

    protected virtual void CustomReapplySingleVertexVisualProperties(VertexControl item)
    {
    }

    protected void ReapplyEdgeVisualProperties()
    {
        foreach (var item in EdgesList.Values)
            ReapplySingleEdgeVisualProperties(item);
    }

    protected virtual void CustomReapplySingleEdgeVisualProperties(EdgeControl item)
    {
    }

    protected void ReapplySingleEdgeVisualProperties(EdgeControl item)
    {
        if (_edgesDragEnabled != null) DragBehaviour.SetIsDragEnabled(item, _edgesDragEnabled.Value);
        if (_svEdgeDashStyle != null) item.DashStyle = _svEdgeDashStyle.Value;
        if (_svShowEdgeArrows != null)
            item.SetCurrentValue(EdgeControlBase.ShowArrowsProperty, _svShowEdgeArrows.Value);
        CustomReapplySingleEdgeVisualProperties(item);
    }


    private EdgeDashStyle? _svEdgeDashStyle; // EdgeDashStyle.Solid;

    /// <summary>
    /// Sets all edges dash style
    /// </summary>
    /// <param name="style">Selected style</param>
    public void SetEdgesDashStyle(EdgeDashStyle style)
    {
        _svEdgeDashStyle = style;
        foreach (var item in EdgesList)
            item.Value.DashStyle = style;
    }

    private bool? _svShowEdgeArrows;

    /// <summary>
    /// Show or hide all edges arrows. Default value is True.
    /// </summary>
    /// <param name="isEnabled">Boolean value</param>
    public void ShowAllEdgesArrows(bool isEnabled = true)
    {
        _svShowEdgeArrows = isEnabled;
        foreach (var item in _edgesList.Values)
            item.SetCurrentValue(EdgeControlBase.ShowArrowsProperty, isEnabled);
        InvalidateMeasure();
    }

    //private bool? _svShowEdgeLabels;
    /// <summary>
    /// Show or hide all edges labels
    /// </summary>
    /// <param name="isEnabled">Boolean value</param>
    public void ShowAllEdgesLabels(bool isEnabled = true)
    {
        // Use SetCurrentValue to avoid breaking any existing bindings on the ShowLabel styled property.
        foreach (var label in _edgesList.Values.SelectMany(item => item.EdgeLabelControls))
            (label as Control)?.SetCurrentValue(EdgeLabelControl.ShowLabelProperty, isEnabled);

        InvalidateVisual();
    }

    private bool? _svVertexLabelShow;

    /// <summary>
    /// Show or hide all vertex labels
    /// </summary>
    /// <param name="isEnabled">Boolean value</param>
    public void ShowAllVerticesLabels(bool isEnabled = true)
    {
        _svVertexLabelShow = isEnabled;
        foreach (var item in _vertexList.Values)
            item.SetCurrentValue(VertexControlBase.ShowLabelProperty, isEnabled);
        InvalidateVisual();
    }

    //private bool? _svAlignEdgeLabels;
    /// <summary>
    /// Aligns all labels with edges or displays them horizontaly
    /// </summary>
    /// <param name="isEnabled">Boolean value</param>
    public void AlignAllEdgesLabels(bool isEnabled = true)
    {
        foreach (var item in _edgesList.Values)
            item.EdgeLabelControls.ForEach(l => l.AlignToEdge = isEnabled);
        InvalidateVisual();
    }

    private bool? _svVerticesDragEnabled;
    private bool? _svVerticesDragUpdateEdges;

    /// <summary>
    /// Sets drag mode for all vertices
    /// </summary>
    /// <param name="isEnabled">Is drag mode enabled</param>
    /// <param name="updateEdgesOnMove">Is edges update enabled while dragging (use this if you have edge routing algorithms enabled)</param>
    public void SetVerticesDrag(bool isEnabled, bool updateEdgesOnMove = false)
    {
        _svVerticesDragEnabled = isEnabled;
        _svVerticesDragUpdateEdges = updateEdgesOnMove;

        foreach (var item in VertexList)
        {
            DragBehaviour.SetIsDragEnabled(item.Value, isEnabled);
            DragBehaviour.SetUpdateEdgesOnMove(item.Value, updateEdgesOnMove);
        }
    }

    private bool? _edgesDragEnabled;

    /// <summary>
    /// Sets drag mode for all edges
    /// </summary>
    /// <param name="isEnabled">Is drag mode enabled</param>
    public void SetEdgesDrag(bool isEnabled)
    {
        _edgesDragEnabled = isEnabled;

        foreach (var item in EdgesList)
        {
            DragBehaviour.SetIsDragEnabled(item.Value, isEnabled);
        }
    }

    private VertexShape? _svVertexShape; // = VertexShape.Rectangle;

    /// <summary>
    /// Sets math shape for all vertices
    /// </summary>
    /// <param name="shape">Selected math shape</param>
    public void SetVerticesMathShape(VertexShape shape)
    {
        _svVertexShape = shape;
        foreach (var item in VertexList)
            item.Value.SetCurrentValue(VertexControlBase.VertexShapeProperty, shape);
    }

    #endregion
}
