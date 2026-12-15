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
    #region Label factories

    protected virtual void GenerateVertexLabels()
    {
        if (VertexLabelFactory == null) return;
        foreach (var item in _generatedVertexLabelControls)
        {
            Children.Remove(item);
        }

        _generatedVertexLabelControls.Clear();

        foreach (var kvp in VertexList)
        {
            GenerateVertexLabel(kvp.Value);
        }
    }

    protected virtual void GenerateVertexLabel(VertexControl vertexControl)
    {
        var labels = VertexLabelFactory!.CreateLabel(vertexControl);
        var uiElements = labels as Control[] ?? [.. labels];
        // OPTIMIZATION: Check interface implementation without LINQ
        foreach (var l in uiElements)
        {
            if (l is not IVertexLabelControl)
                throw new GX_InvalidDataException(
                    "Generated vertex label should implement IVertexLabelControl interface");
        }

        foreach (var l in uiElements)
        {
            if (_svVertexLabelShow == false || !IsVisible)
                l.IsVisible = false;
            AddCustomChildControl(l);
            _generatedVertexLabelControls.Add(l);
            l.Measure(new Size(double.MaxValue, double.MaxValue));
            ((IVertexLabelControl)l).UpdatePosition();
        }
    }

    protected virtual  void GenerateEdgeLabels()
    {
        if (EdgeLabelFactory == null) return;
        foreach (var item in _generatedEdgeLabelControls)
        {
            Children.Remove(item);
        }

        _generatedEdgeLabelControls.Clear();

        foreach (var kvp in EdgesList)
        {
            GenerateEdgeLabel(kvp.Value);
        }
    }

    protected virtual void GenerateEdgeLabel(EdgeControl edgeControl)
    {
        var labels = EdgeLabelFactory!.CreateLabel(edgeControl);
        var uiElements = labels as Control[] ?? [.. labels];
        foreach (var a in uiElements)
        {
            if (a is not IEdgeLabelControl)
                throw new GX_InvalidDataException("Generated edge label should implement IEdgeLabelControl interface");
            AddCustomChildControl(a);
            _generatedEdgeLabelControls.Add(a);
        }
    }

    #endregion
}
