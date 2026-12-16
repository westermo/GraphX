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
    #region Export and printing

    /// <summary>
    /// Export current graph layout into the PNG image file. layout will be saved in full size.
    /// </summary>
    public virtual void ExportAsPng()
    {
        ExportAsImageDialog(ImageType.PNG);
    }

    /// <summary>
    /// Export current graph layout into the JPEG image file. layout will be saved in full size.
    /// </summary>
    /// <param name="quality">Optional image quality parameter</param>
    public virtual void ExportAsJpeg(int quality = 100)
    {
        ExportAsImageDialog(ImageType.JPEG, true, PrintHelper.DEFAULT_DPI, quality);
    }

    /// <summary>
    /// Export current graph layout into the chosen image file and format. layout will be saved in full size.
    /// </summary>
    /// <param name="itype">Image format</param>
    /// <param name="dpi">Optional image DPI parameter</param>
    /// <param name="useZoomControlSurface">Use zoom control parent surface to render bitmap (only visible zoom content will be exported)</param>
    /// <param name="quality">Optional image quality parameter (for JPEG)</param>
    public virtual void ExportAsImageDialog(ImageType itype, bool useZoomControlSurface = false,
        double dpi = PrintHelper.DEFAULT_DPI, int quality = 100)
    {
        var fileType = itype.ToString();
        string fileExt = itype switch
        {
            ImageType.PNG => "*.png",
            ImageType.JPEG => "*.jpg",
            ImageType.BMP => "*.bmp",
            ImageType.GIF => "*.gif",
            ImageType.TIFF => "*.tiff",
            _ => throw new GX_InvalidDataException("ExportAsImage() -> Unknown output image format specified!"),
        };
        var dlg = new SaveFileDialog
        {
            Filter = String.Format("{0} Image File ({1})|{1}", fileType, fileExt),
            Title =
                $"Exporting graph as {fileType} image..."
        };
        if (dlg.ShowDialog() == true)
        {
            ExportAsImage(dlg.FileName, itype, useZoomControlSurface, dpi, quality);
        }
    }

    public virtual void ExportAsImage(string filename, ImageType itype, bool useZoomControlSurface = false,
        double dpi = PrintHelper.DEFAULT_DPI, int quality = 100)
    {
        PrintHelper.ExportToImage(this, new Uri(filename, UriKind.Absolute), itype, useZoomControlSurface, dpi,
            quality);
    }

    private USize _oldSizeExpansion;

    /// <summary>
    /// Print whole visual graph
    /// </summary>
    /// <param name="description">Optional header description</param>
    /// <param name="margin">Optional side margin</param>
    public virtual void PrintDialog(string description = "", int margin = 0)
    {
        PrintHelper.PrintToFit(this, description, margin);
    }

    /// <summary>
    /// Sets GraphArea into printing mode when its size will be recalculated on each measuer and child controls will be arranged accordingly.
    /// Use with caution. Can spoil normal work while active but is essential to set before printing or grabbing an image.
    /// </summary>
    /// <param name="value">True or False</param>
    /// <param name="offsetControls">Offset child controls to fit into GraphArea control size</param>
    /// <param name="margin">Optional print area margin around the graph</param>
    public override void SetPrintMode(bool value, bool offsetControls = true, int margin = 0)
    {
        if (IsInPrintMode == value) return;
        IsInPrintMode = value;

        if (IsInPrintMode)
        {
            //set parent background
            if (Parent is ZoomControl parent)
                Background = parent.Background;
            //set margin
            _oldSizeExpansion = SideExpansionSize;
            SideExpansionSize = margin == 0 ? new USize(0, 0) : new USize(margin, margin);
        }
        else
        {
            //reset margin
            SideExpansionSize = _oldSizeExpansion;
            //clear background
            if (Parent is ZoomControl)
                Background = Brushes.Transparent;
        }

        if (offsetControls)
        {
            //var offset = ContentSize.TopLeft;
            var offset = new Point(ContentSize.TopLeft.X - (margin == 0 ? 0 : margin * .5),
                ContentSize.TopLeft.Y - (margin == 0 ? 0 : margin * .5));

            foreach (UIElement child in Children)
            {
                //skip edge controls
                if (child is EdgeControl) continue;
                //get current position
                var pos = new Point(GetX(child), GetY(child));
                //skip children with unset coordinates
                if (double.IsNaN(pos.X) || double.IsInfinity(pos.X)) continue;
                //adjust coordinates
                SetX(child, pos.X - (IsInPrintMode ? offset.X : -offset.X));
                SetY(child, pos.Y - (IsInPrintMode ? offset.Y : -offset.Y), true);
            }
        }

        InvalidateMeasure();
        UpdateLayout();
        EdgesList.Values.ForEach(a => a.UpdateEdge());
    }

    /// <summary>
    /// Print current visual graph layout as visible in ZoomControl (if wrapped in)
    /// </summary>
    /// <param name="description">Optional header description</param>
    public virtual void PrintVisibleAreaDialog(string description = "")
    {
        UIElement vis = this;

        //Printing does not run the frame callback that flushes deferred edge updates
        PrintHelper.FlushPendingEdgeUpdatesForCapture(this);

        if (Parent is IZoomControl zoomControl)
            vis = zoomControl.PresenterVisual;
        else
        {
            var frameworkElement = Parent as FrameworkElement;
            if (frameworkElement?.Parent is IZoomControl)
                vis = ((IZoomControl)frameworkElement.Parent).PresenterVisual;
        }

        PrintHelper.PrintVisualDialog(vis, description);
    }

    #endregion
}
