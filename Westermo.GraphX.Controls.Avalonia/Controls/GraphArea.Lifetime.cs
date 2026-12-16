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
    #region IDisposable

    /// <summary>
    /// Gets if object has been disposed and can't be used anymore
    /// </summary>
    public bool IsDisposed { get; private set; }

    public void Dispose()
    {
        CancelRelayout();
        _logicCoreReactionCts?.Dispose();
        _stateStorage?.Dispose();
        _layoutCancellationSource?.Dispose();
        IsDisposed = true;
        OnDispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Runs when base dispose is done
    /// </summary>
    protected virtual void OnDispose()
    {
        ClearLayout();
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
        {
            Children.Clear();
            _generatedVertexLabelControls.Clear();
            _generatedEdgeLabelControls.Clear();
            RecreateBatchedEdgeLayerAfterChildrenClear();
        }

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
        // Avoid enumerating Children via OfType<T>().FirstOrDefault(closure) -
        // the control reference itself is what we need to check/move.
        if (control is not Control result) return;
        if (!Children.Contains(result)) return;
        Children.Remove(result);
        if (toFront) Children.Add(result);
        else Children.Insert(0, result);
        if (!moveLabels) return;
        var vResult = result as VertexControl;
        var eResult = result as EdgeControl;
        Control? element = null;
        if (vResult?.VertexLabelControl != null)
            element = (Control)vResult.VertexLabelControl;
        if (eResult?.EdgeLabelControls.Count > 0)
        {
            eResult.EdgeLabelControls.ForEach(l =>
            {
                if (Children.Contains((Control)l))
                {
                    Children.Remove((Control)l);
                    if (toFront) Children.Add((Control)l);
                    else Children.Insert(0, (Control)l);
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

    #endregion
}
