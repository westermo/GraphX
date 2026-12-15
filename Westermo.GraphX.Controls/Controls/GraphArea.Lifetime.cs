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
    #region IDisposable

    /// <summary>
    /// Gets if object has been disposed and can't be used anymore
    /// </summary>
    public bool IsDisposed { get; private set; }

    public void Dispose()
    {
        CancelRelayout(); // In case some asynchronouse relayout is active
        DiscardPendingEndpointEdgeUpdates();
        IsDisposed = true;
        if (_stateStorage != null)
        {
            _stateStorage.Dispose();
            _stateStorage = null;
        }

        if (LogicCore != null)
        {
            LogicCore.Dispose();
            LogicCore = null;
        }

        MoveAnimation = null;
        DeleteAnimation = null;
        MouseOverAnimation = null;
        OnDispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Runs when base dispose is done
    /// </summary>
    protected virtual void OnDispose()
    {
    }

    /// <summary>
    /// Clear graph visual layout (all edges, vertices and their states storage if any) and (optionally) LogicCore
    /// </summary>
    /// <param name="removeCustomObjects">Also remove any possible custom objects</param>
    /// <param name="clearStates">Also clear states storage (if you select clearLogicCore it will be cleaned anyway)</param>
    /// <param name="clearLogicCore">Also clear LogiCore data</param>
    public virtual void ClearLayout(bool removeCustomObjects = true, bool clearStates = false,
        bool clearLogicCore = false)
    {
        RemoveAllEdges();
        RemoveAllVertices();
        if (removeCustomObjects)
            Children.Clear();
        CreateNewStateStorage();

        if (clearLogicCore)
            LogicCore?.Clear();

        if (clearLogicCore || clearStates)
        {
            _stateStorage?.Dispose();
        }
    }

    protected virtual void CreateNewStateStorage()
    {
        _stateStorage = new StateStorage<TVertex, TEdge, TGraph>(this);
    }

    #endregion

    #region MoveTo routines

    /// <summary>
    /// Move specified visual entity on top of the visual tree
    /// </summary>
    /// <param name="control">Visual entity</param>
    /// <param name="moveLabels">Also move attached labels (if any)</param>
    public virtual void MoveToFront<T>(T control, bool moveLabels = true)
        where T : class
    {
        MoveTo(true, control, moveLabels);
    }

    /// <summary>
    /// Move specified visual entity to the bottom of the visual tree
    /// </summary>
    /// <param name="control">Visual entity</param>
    /// <param name="moveLabels">Also move attached labels (if any). Disable to decrease performance hit if you don't use labels.</param>
    public virtual void MoveToBack<T>(T control, bool moveLabels = true)
        where T : class
    {
        MoveTo(false, control, moveLabels);
    }

    /// <summary>
    /// Internal method to process MoveTo public methods
    /// </summary>
    /// <typeparam name="T">Control type</typeparam>
    /// <param name="toFront">If True - move to front overwise move to back</param>
    /// <param name="control">Control</param>
    /// <param name="moveLabels">Also move labels</param>
    protected virtual void MoveTo<T>(bool toFront, T control, bool moveLabels = true)
        where T : class
    {
        var result = (UIElement?)(object?)Children.OfType<T>().FirstOrDefault(a => a == control);
        if (result == null) return;
        if (!Children.Contains(result)) return;
        Children.Remove(result);
        if (toFront) Children.Add(result);
        else Children.Insert(0, result);
        if (moveLabels)
        {
            var vResult = result as VertexControl;
            var eResult = result as EdgeControl;
            UIElement? element = null;
            if (vResult?.VertexLabelControl != null)
                element = (UIElement)vResult.VertexLabelControl;
            if (eResult?.EdgeLabelControls.Count > 0)
            {
                eResult.EdgeLabelControls.ForEach(l =>
                {
                    if (Children.Contains((UIElement)l))
                    {
                        Children.Remove((UIElement)l);
                        if (toFront) Children.Add((UIElement)l);
                        else Children.Insert(0, (UIElement)l);
                    }
                });
            }
            else if (element != null && Children.Contains(element))
            {
                Children.Remove(element);
                if (toFront) Children.Add(element);
                else Children.Insert(0, element);
            }
        }
    }

    #endregion
}
