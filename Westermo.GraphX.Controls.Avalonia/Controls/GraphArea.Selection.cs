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
        if (SelectedVertices is null) return;
        switch (SelectionMode)
        {
            case SelectionMode.Single:
            {
                // Single selection mode: always replace selection with the clicked vertex
                if (vc.Vertex is TVertex v)
                {
                    ClearSelectionState();
                    SelectedVertices.Clear();
                    SelectedVertices.Add(v);
                    vc.IsSelected = true;
                }

                break;
            }
            case SelectionMode.AlwaysSelected:
            {
                // AlwaysSelected mode: at least one item must remain selected
                // Clicking a vertex selects it; if already selected and it's the only one, keep it selected
                if (vc.Vertex is TVertex v)
                {
                    if (SelectedVertices.Contains(v) && SelectedVertices.Count == 1)
                    {
                        // Cannot deselect the only selected vertex - keep it selected
                        break;
                    }

                    ClearSelectionState();
                    SelectedVertices.Clear();
                    SelectedVertices.Add(v);
                    vc.IsSelected = true;
                }

                break;
            }
            case SelectionMode.Toggle:
            {
                // Toggle mode: clicking always toggles selection state without requiring modifier keys
                if (vc.Vertex is TVertex v)
                {
                    if (!SelectedVertices.Add(v))
                    {
                        SelectedVertices.Remove(v);
                        vc.IsSelected = false;
                    }
                    else
                    {
                        vc.IsSelected = true;
                    }
                }

                break;
            }
            default:
            case SelectionMode.Multiple:
            {
                // Multiple selection mode: requires modifier keys to extend/toggle selection
                if (vc.Vertex is not TVertex v) return;
                if (keys.HasFlag(KeyModifiers.Control))
                {
                    // Ctrl+Click: toggle selection of the clicked vertex
                    if (!SelectedVertices.Add(v))
                    {
                        SelectedVertices.Remove(v);
                        vc.IsSelected = false;
                    }
                    else
                    {
                        vc.IsSelected = true;
                    }
                }
                else if (keys.HasFlag(KeyModifiers.Shift))
                {
                    // Shift+Click: add to selection
                    SelectedVertices.Add(v);
                    vc.IsSelected = true;
                }
                else if (SelectedVertices.Contains(v))
                {
                    // Click on already selected vertex without modifiers: keep selection intact
                    // This allows dragging a group of selected vertices
                }
                else
                {
                    // Click on unselected vertex without modifiers: replace selection
                    ClearSelectionState();
                    SelectedVertices.Clear();
                    SelectedVertices.Add(v);
                    vc.IsSelected = true;
                }

                break;
            }
        }
    }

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
