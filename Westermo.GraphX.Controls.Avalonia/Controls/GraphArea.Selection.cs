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
    /// <summary>
    /// Synchronizes the IsSelected property on all vertex controls based on SelectedVertices collection.
    /// Call this method after programmatically modifying SelectedVertices to update visual states.
    /// </summary>
    public void SyncVertexSelectionState()
    {
        if (SelectedVertices is null)
        {
            // No selection tracking - clear all selection states
            ClearSelectionState();
            return;
        }

        // Update IsSelected for each vertex control based on whether it's in the selection set
        foreach (var kvp in _vertexList)
        {
            kvp.Value.IsSelected = SelectedVertices.Contains(kvp.Key);
        }
    }

    internal override void OnVertexSelected(VertexControl vc, PointerEventArgs e, KeyModifiers keys)
    {
        base.OnVertexSelected(vc, e, keys);
        if (SelectedVertices is null || vc.Vertex is not TVertex v) return;

        var change = VertexSelection.ApplyClick(SelectedVertices, v, ToSelectionBehavior(SelectionMode),
            keys.HasFlag(KeyModifiers.Control), keys.HasFlag(KeyModifiers.Shift));
        switch (change)
        {
            case VertexSelectionChange.Replaced:
                ClearSelectionState();
                vc.IsSelected = true;
                break;
            case VertexSelectionChange.Selected:
                vc.IsSelected = true;
                break;
            case VertexSelectionChange.Deselected:
                vc.IsSelected = false;
                break;
        }
    }

    /// <summary>
    /// Maps the Avalonia selection mode to the shared selection behaviour. Unknown or combined flag values fall
    /// back to <see cref="VertexSelectionBehavior.Multiple"/>.
    /// </summary>
    private static VertexSelectionBehavior ToSelectionBehavior(SelectionMode mode) => mode switch
    {
        SelectionMode.Single => VertexSelectionBehavior.Single,
        SelectionMode.Toggle => VertexSelectionBehavior.Toggle,
        SelectionMode.AlwaysSelected => VertexSelectionBehavior.AlwaysSelected,
        _ => VertexSelectionBehavior.Multiple
    };

    /// <summary>
    /// Clears IsSelected on all vertex controls. Used internally when replacing selection.
    /// </summary>
    private void ClearSelectionState()
    {
        foreach (var kvp in _vertexList)
        {
            kvp.Value.IsSelected = false;
        }
    }
}
