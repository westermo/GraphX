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

/// <summary>
/// Generic graph visualization control that displays vertices and edges using a customizable layout algorithm.
/// </summary>
/// <typeparam name="TVertex">The type of vertex data objects. Must implement <see cref="IGraphXVertex"/>.</typeparam>
/// <typeparam name="TEdge">The type of edge data objects. Must implement <see cref="IGraphXEdge{TVertex}"/>.</typeparam>
/// <typeparam name="TGraph">The type of the graph data structure. Must be a mutable bidirectional graph.</typeparam>
/// <remarks>
/// GraphArea is the main visualization control for graphs. It provides:
/// - Automatic vertex and edge layout using configurable algorithms
/// - Support for vertex and edge selection
/// - Event handling for user interactions
/// - Integration with ZoomControl for pan/zoom functionality
/// - State storage for saving and restoring graph layouts
/// - Level-of-detail rendering for large graphs
/// - Custom control factories for vertices and edges
/// </remarks>
public partial class GraphArea<TVertex, TEdge, TGraph> : GraphAreaBase, IDisposable
    where TVertex : class, IGraphXVertex
    where TEdge : class, IGraphXEdge<TVertex>
    where TGraph : class, IMutableBidirectionalGraph<TVertex, TEdge>
{
    #region My properties

    static GraphArea()
    {
        LogicCoreProperty.Changed.AddClassHandler<GraphArea<TVertex, TEdge, TGraph>>(LogicCoreChanged);
    }

    /// <summary>
    /// Gets or sets vertex label control factory. Vertex labels will be generated at the end of the graph generation process.
    /// </summary>
    public ILabelFactory<Control>? VertexLabelFactory { get; set; }

    /// <summary>
    /// Gets or sets edge label control factory. Edge labels will be generated at the end of the graph generation process.
    /// </summary>
    public ILabelFactory<Control>? EdgeLabelFactory { get; set; }

    /// <summary>
    /// Gets or sets in which order GraphX controls are drawn
    /// </summary>
    public ControlDrawOrder ControlsDrawOrder { get; set; }


    public static readonly StyledProperty<ISet<TVertex>?> SelectedVerticesProperty =
        AvaloniaProperty.Register<GraphAreaBase, ISet<TVertex>?>(
            nameof(SelectedVertices));

    /// <summary>
    /// Gets or sets the collection of currently selected vertex data objects.
    /// Bind to this property to track and control vertex selection state.
    /// </summary>
    public ISet<TVertex>? SelectedVertices
    {
        get => GetValue(SelectedVerticesProperty);
        set => SetValue(SelectedVerticesProperty, value);
    }

    public static readonly StyledProperty<SelectionMode> SelectionModeProperty =
        AvaloniaProperty.Register<GraphAreaBase, SelectionMode>(
            nameof(SelectionMode), SelectionMode.Multiple);

    /// <summary>
    /// Gets or sets the vertex selection mode.
    /// <see cref="Avalonia.Controls.SelectionMode.Single"/> allows only one vertex to be selected at a time.
    /// <see cref="Avalonia.Controls.SelectionMode.Multiple"/> allows multiple vertices to be selected. Default is Multiple.
    /// </summary>
    public SelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    public static readonly StyledProperty<IGXLogicCore<TVertex, TEdge, TGraph>?> LogicCoreProperty =
        AvaloniaProperty.Register<GraphAreaBase, IGXLogicCore<TVertex, TEdge, TGraph>?>(
            nameof(LogicCore));

    private static void LogicCoreChanged(GraphArea<TVertex, TEdge, TGraph> graph, AvaloniaPropertyChangedEventArgs args)
    {
        if (graph.Parent == null) return;
        Task.Run(graph.LogicCoreAction);
    }

    private CancellationTokenSource? _logicCoreReactionCts;

    private async Task LogicCoreAction()
    {
        try
        {
            if (_logicCoreReactionCts != null)
            {
                await _logicCoreReactionCts.CancelAsync();
                _logicCoreReactionCts.Dispose();
            }

            _logicCoreReactionCts = new CancellationTokenSource();
            await OnLogicCore(_logicCoreReactionCts.Token);
        }
        catch (OperationCanceledException)
        {
            //ignore
        }
        catch (Exception ex)
        {
            Debug.WriteLine("LogicCore reaction error: " + ex);
        }
    }

    private async Task OnLogicCore(CancellationToken cancellationToken)
    {
        switch (LogicCoreChangeAction)
        {
            case LogicCoreChangedAction.GenerateGraph:
            case LogicCoreChangedAction.GenerateGraphWithEdges:
                await GenerateGraph(cancellation: cancellationToken);
                break;
            case LogicCoreChangedAction.RelayoutGraph:
                await RelayoutGraph(cancellationToken);
                break;
            case LogicCoreChangedAction.RelayoutGraphWithEdges:
                await RelayoutGraph(true, cancellationToken);
                break;
            case LogicCoreChangedAction.None:
            default:
                break;
        }
    }

    /// <summary>
    /// Gets or sets GraphX logic core object that will drive this visual
    /// </summary>
    public IGXLogicCore<TVertex, TEdge, TGraph>? LogicCore
    {
        get => GetValue(LogicCoreProperty);
        set => SetValue(LogicCoreProperty, value);
    }

    /// <summary>
    /// Gets or sets control factory class that allows you to define what vertex and edge controls will be generated by GraphX
    /// </summary>
    public IGraphControlFactory ControlFactory { get; set; }

    /// <summary>
    /// Gets logic core unsafely converted to specified type
    /// </summary>
    /// <typeparam name="T">Logic core type</typeparam>
    public T GetLogicCore<T>()
    {
        return (T)LogicCore!;
    }

    /// <summary>
    /// Sets the logic core that controls layout algorithms and graph operations.
    /// </summary>
    /// <param name="core">The logic core instance to use.</param>
    public void SetLogicCore(IGXLogicCore<TVertex, TEdge, TGraph> core)
    {
        LogicCore = core;
    }

    /// <summary>
    /// Gets or sets if visual properties such as edge dash style or vertex shape should be automatically reapplied to visuals when graph is regenerated.
    /// True by default.
    /// </summary>
    public bool EnableVisualPropsRecovery { get; set; }

    /// <summary>
    /// Gets or sets if visual properties such as edge dash style or vertex shape should be automatically applied to newly added visuals which are added using AddVertex() or AddEdge() or similar methods.
    /// True by default.
    /// </summary>
    public bool EnableVisualPropsApply { get; set; }

    /// <summary>
    /// Link to LogicCore. Gets if edge routing is used.
    /// </summary>
    internal override bool IsEdgeRoutingEnabled => LogicCore is { IsEdgeRoutingEnabled: true };

    /// <summary>
    /// Link to LogicCore. Gets if parallel edges are enabled.
    /// </summary>
    internal override bool EnableParallelEdges => LogicCore is { EnableParallelEdges: true };

    /// <summary>
    /// Link to LogicCore. Gets if edge curving is used.
    /// </summary>
    internal override bool EdgeCurvingEnabled => LogicCore is { EdgeCurvingEnabled: true };

    /// <summary>
    /// Link to LogicCore. Gets edge curving tolerance.
    /// </summary>
    internal override double EdgeCurvingTolerance => LogicCore?.EdgeCurvingTolerance ?? 0;

    /// <summary>
    /// Add custom control for
    /// </summary>
    /// <param name="control"></param>
    public virtual void AddCustomChildControl(Control control)
    {
        if (!Children.Contains(control))
            Children.Add(control);
        SetX(control, 0);
        SetY(control, 0);
    }

    /// <summary>
    /// Inserts custom control into GraphArea
    /// </summary>
    /// <param name="index">Insertion index</param>
    /// <param name="control">Custom control</param>
    public virtual void InsertCustomChildControl(int index, Control control)
    {
        Children.Insert(index, control);
        SetX(control, 0);
        SetY(control, 0);
    }

    /// <summary>
    /// Remove custom control from GraphArea children.
    /// </summary>
    /// <param name="control">Custom control</param>
    public virtual void RemoveCustomChildControl(Control control)
    {
        Children.Remove(control);
    }

    /// <summary>
    /// Returns all child controls of specified type using optional condition predicate
    /// </summary>
    /// <typeparam name="T">Type of the child</typeparam>
    public IEnumerable<T> GetChildControls<T>(Func<T, bool>? condition = null)
    {
        return condition == null ? Children.OfType<T>() : Children.OfType<T>().Where(condition);
    }

    #region StateStorage

    private StateStorage<TVertex, TEdge, TGraph>? _stateStorage;

    /// <summary>
    /// Provides methods for saving and loading graph layout states
    /// </summary>
    public StateStorage<TVertex, TEdge, TGraph> StateStorage
    {
        get
        {
            if (_stateStorage == null && !IsDisposed)
                CreateNewStateStorage();
            return _stateStorage!;
        }
        private set => _stateStorage = value;
    }

    #endregion

    private readonly Dictionary<TEdge, EdgeControl> _edgesList = [];
    private readonly Dictionary<TVertex, VertexControl> _vertexList = [];

    // Tracked label controls added via GenerateVertexLabel()/GenerateEdgeLabel(), so that
    // GenerateVertexLabels()/GenerateEdgeLabels() don't need to scan the whole Children
    // collection (vertices + edges + labels) just to find previously generated labels to remove.
    private readonly HashSet<Control> _generatedVertexLabelControls = [];
    private readonly HashSet<Control> _generatedEdgeLabelControls = [];

    internal int GeneratedVertexLabelCount => _generatedVertexLabelControls.Count;
    internal int GeneratedEdgeLabelCount => _generatedEdgeLabelControls.Count;

    /// <summary>
    /// Gets edge controls read only collection. To modify collection use AddEdge() RemoveEdge() methods.
    /// </summary>
    public IDictionary<TEdge, EdgeControl> EdgesList => _edgesList;

    /// <summary>
    /// Gets vertex controls read only collection. To modify collection use AddVertex() RemoveVertex() methods.
    /// </summary>
    public IDictionary<TVertex, VertexControl> VertexList => _vertexList;

    #endregion

    #region Level of Detail Implementation

    /// <inheritdoc/>
    protected override void ApplyEdgeLodSettings(bool showArrows, bool showLabels)
    {
        foreach (var edge in _edgesList.Values)
        {
            // Apply arrow visibility based on LOD
            edge.SetCurrentValue(EdgeControlBase.ShowArrowsProperty, showArrows);

            // Apply label visibility based on LOD
            foreach (var label in edge.EdgeLabelControls)
            {
                if (label is Control control)
                {
                    control.IsVisible = showLabels && label.ShowLabel;
                }
            }
        }
    }

    /// <inheritdoc/>
    protected override void ApplyVertexLodSettings(bool showLabels)
    {
        foreach (var vertex in _vertexList.Values)
        {
            if (vertex.VertexLabelControl is Control label)
            {
                label.IsVisible = showLabels && vertex.ShowLabel;
            }
        }
    }

    #endregion

    public GraphArea()
    {
        EnableVisualPropsRecovery = true;
        EnableVisualPropsApply = true;
        EdgeLabelFactory = new DefaultEdgeLabelFactory();

        VertexLabelFactory = new DefaultVertexLabelFactory();
        ControlFactory = new GraphControlFactory(this);
    }
}
