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
    #region Label factories

    protected virtual void GenerateVertexLabels()
    {
        if (VertexLabelFactory == null) return;
        Children.OfType<IVertexLabelControl>().Cast<UIElement>().ToList().ForEach(a => Children.Remove(a));
        VertexList.ForEach(a => { GenerateVertexLabel(a.Value); });
    }

        protected virtual void GenerateVertexLabel(VertexControl vertexControl)
        {
            var labels = VertexLabelFactory!.CreateLabel(vertexControl);
            var uiElements = labels as UIElement[] ?? [.. labels];
            if (uiElements.Any(l => l is not IVertexLabelControl))
                throw new GX_InvalidDataException(
                    "Generated vertex label should implement IVertexLabelControl interface");
            uiElements.ForEach(l =>
            {
                if (_svVertexLabelShow == false || vertexControl.Visibility != Visibility.Visible)
                    l.Visibility = Visibility.Collapsed;
                AddCustomChildControl(l);
                l.Measure(new USize(double.MaxValue, double.MaxValue));
                ((IVertexLabelControl)l).UpdatePosition();
            });
        }

    protected virtual void GenerateEdgeLabels()
    {
        if (EdgeLabelFactory == null) return;
        Children.OfType<IEdgeLabelControl>().Cast<UIElement>().ToList().ForEach(a => Children.Remove(a));
        EdgesList.ForEach(a => { GenerateEdgeLabel(a.Value); });
    }

        protected virtual void GenerateEdgeLabel(EdgeControl edgeControl)
        {
            var labels = EdgeLabelFactory!.CreateLabel(edgeControl);
            var uiElements = labels as UIElement[] ?? [.. labels];
            if (uiElements.Any(a => a is not IEdgeLabelControl))
                throw new GX_InvalidDataException("Generated edge label should implement IEdgeLabelControl interface");

        uiElements.ForEach(l =>
        {
            AddCustomChildControl(l);
            l.Measure(new USize(double.MaxValue, double.MaxValue));
            ((IEdgeLabelControl)l).UpdatePosition();
        });
    }

    #endregion
}
