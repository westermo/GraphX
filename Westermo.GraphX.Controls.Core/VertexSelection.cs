using System;
using System.Collections.Generic;

namespace Westermo.GraphX.Controls.Core;

/// <summary>
/// How clicking a vertex changes the vertex selection.
/// </summary>
public enum VertexSelectionBehavior
{
    /// <summary>Clicking a vertex always replaces the selection with that vertex.</summary>
    Single,

    /// <summary>
    /// Clicking an unselected vertex replaces the selection; the toggle modifier (e.g. Ctrl) toggles a vertex and the
    /// extend modifier (e.g. Shift) adds it. Clicking an already selected vertex keeps the selection (for group drag).
    /// </summary>
    Multiple,

    /// <summary>Clicking a vertex toggles its selection state without requiring modifiers.</summary>
    Toggle,

    /// <summary>Like <see cref="Single"/>, but the last selected vertex cannot be deselected.</summary>
    AlwaysSelected
}

/// <summary>
/// Result of <see cref="VertexSelection.ApplyClick{TVertex}"/>, telling the UI layer which visual selection
/// states to update.
/// </summary>
public enum VertexSelectionChange
{
    /// <summary>Nothing changed.</summary>
    None,

    /// <summary>The selection was replaced by the clicked vertex: clear all visual states, then select it.</summary>
    Replaced,

    /// <summary>The clicked vertex is selected (newly added or re-affirmed).</summary>
    Selected,

    /// <summary>The clicked vertex was removed from the selection.</summary>
    Deselected
}

/// <summary>
/// Framework-independent vertex click-selection rules.
/// </summary>
public static class VertexSelection
{
    /// <summary>
    /// Updates <paramref name="selection"/> for a click on <paramref name="vertex"/> and reports how the visual
    /// selection state must change.
    /// </summary>
    /// <param name="selection">The selected vertices; modified in place.</param>
    /// <param name="vertex">The clicked vertex.</param>
    /// <param name="behavior">The selection behaviour.</param>
    /// <param name="toggleModifier">Whether the toggle modifier (e.g. Ctrl) is pressed.</param>
    /// <param name="extendModifier">Whether the extend modifier (e.g. Shift) is pressed.</param>
    public static VertexSelectionChange ApplyClick<TVertex>(ISet<TVertex> selection, TVertex vertex,
        VertexSelectionBehavior behavior, bool toggleModifier, bool extendModifier)
    {
        ArgumentNullException.ThrowIfNull(selection);
        switch (behavior)
        {
            case VertexSelectionBehavior.Single:
                return Replace(selection, vertex);
            case VertexSelectionBehavior.AlwaysSelected:
                // The only selected vertex cannot be deselected.
                if (selection.Count == 1 && selection.Contains(vertex))
                    return VertexSelectionChange.None;
                return Replace(selection, vertex);
            case VertexSelectionBehavior.Toggle:
                return Toggle(selection, vertex);
            default:
                if (toggleModifier)
                    return Toggle(selection, vertex);
                if (extendModifier)
                {
                    selection.Add(vertex);
                    return VertexSelectionChange.Selected;
                }

                // Clicking an already selected vertex keeps the selection intact so the group can be dragged.
                return selection.Contains(vertex) ? VertexSelectionChange.None : Replace(selection, vertex);
        }
    }

    private static VertexSelectionChange Replace<TVertex>(ISet<TVertex> selection, TVertex vertex)
    {
        selection.Clear();
        selection.Add(vertex);
        return VertexSelectionChange.Replaced;
    }

    private static VertexSelectionChange Toggle<TVertex>(ISet<TVertex> selection, TVertex vertex)
    {
        if (selection.Add(vertex))
            return VertexSelectionChange.Selected;
        selection.Remove(vertex);
        return VertexSelectionChange.Deselected;
    }
}
