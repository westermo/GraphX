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
    #region Sizes operations

    /// <summary>
    /// Get vertex control sizes
    /// </summary>
    public Dictionary<TVertex, Size> GetVertexSizes()
    {
        //measure if needed and get all vertex sizes
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        //single pass: capacity is an upper bound (excluded vertices are simply not added)
        var vertexSizes = new Dictionary<TVertex, Size>(_vertexList.Count);
        foreach (var vc in _vertexList)
        {
            if (((IGraphXVertex)vc.Value.Vertex!).SkipProcessing == ProcessingOptionEnum.Exclude) continue;
            vertexSizes[vc.Key] = new Size(vc.Value.DesiredSize.Width, vc.Value.DesiredSize.Height);
        }

        return vertexSizes;
    }


    public Dictionary<TVertex, Size> GetVertexSizesAndPositions(
        out IDictionary<TVertex, Point> vertexPositions)
    {
        //single pass over vertices (capacity is an upper bound; excluded vertices are simply not added)
        var vertexSizes = new Dictionary<TVertex, Size>(_vertexList.Count);
        var positions = new Dictionary<TVertex, Point>(_vertexList.Count);
        foreach (var vc in _vertexList)
        {
            if (((IGraphXVertex)vc.Value.Vertex!).SkipProcessing == ProcessingOptionEnum.Exclude) continue;
            vertexSizes[vc.Key] = new Size(vc.Value.DesiredSize.Width, vc.Value.DesiredSize.Height);
            positions[vc.Key] = vc.Value.GetPosition();
        }

        vertexPositions = positions;
        return vertexSizes;
    }

    /// <summary>
    /// Returns all vertices positions list
    /// </summary>
    public Dictionary<TVertex, Point> GetVertexPositions()
    {
        var positions = new Dictionary<TVertex, Point>(_vertexList.Count);
        foreach (var vc in _vertexList)
        {
            if (((IGraphXVertex)vc.Value.Vertex!).SkipProcessing == ProcessingOptionEnum.Exclude) continue;
            positions[vc.Key] = vc.Value.GetPosition();
        }

        return positions;
    }

    #endregion

    #region PreloadVertexes()

    /// <summary>
    /// For manual graph generation only!
    /// Generates visual objects for all vertices and edges w/o any algorithms. Objects are hidden by default. Optionally, sets vertex coordinates.
    /// If there is any edge routing algorithm needed then it should be set before the call to this method.
    /// </summary>
    /// <param name="positions">Optional vertex positions</param>
    /// <param name="showObjectsIfPosSpecified">If True, all objects will be made visible when positions are specified</param>
    /// <param name="autoresolveIds">Automatically assign unique Ids to data objects. Can be vital for different GraphX logic parts such as parallel edges.</param>
    public virtual void PreloadGraph(Dictionary<TVertex, Point>? positions = null,
        bool showObjectsIfPosSpecified = true, bool autoresolveIds = true)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        if (LogicCore.Graph == null)
            throw new GX_InvalidDataException("LogicCore.Graph -> Not initialized!");

        if (autoresolveIds)
            AutoresolveIds(false);

        PreloadVertexes();

        if (positions != null)
        {
            foreach (var item in positions)
            {
                if (VertexList.TryGetValue(item.Key, out var value))
                    value.SetPosition(item.Value);
                VertexList[item.Key].SetCurrentValue(PositioningCompleteProperty, true);
            }
        }

        UpdateLayout();
        RestoreAlgorithmStorage();
        GenerateAllEdges(positions != null, false);
    }

    /// <summary>
    /// Clears all visual objects and generates VertexControl objects from specified graph. All vertices are created hidden by default.
    /// This method can be used for custom external algorithm implementations or manual visual graph population.
    /// </summary>
    /// <param name="graph">Data graph, by default is null and uses LogicCore.Graph as the source</param>
    /// <param name="dataContextToDataItem">Sets DataContext property to vertex data item of the control</param>
    /// <param name="forceVisPropRecovery"></param>
    public virtual void PreloadVertexes(TGraph? graph = null, bool dataContextToDataItem = true,
        bool forceVisPropRecovery = false)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        if (graph == null && LogicCore.Graph == null)
            throw new GX_InvalidDataException("graph param empty and LogicCore.Graph -> Not initialized!");
        graph ??= LogicCore.Graph;

        //clear edge and vertex controls
        RemoveAllVertices();
        RemoveAllEdges();

        //preload vertex controls
        foreach (var it in graph.Vertices.Where(a => a.SkipProcessing != ProcessingOptionEnum.Exclude))
        {
            var vc = ControlFactory.CreateVertexControl(it);
            vc.DataContext = dataContextToDataItem ? it : null;
            vc.SetCurrentValue(PositioningCompleteProperty,
                false); // Style can make them invisible until positioning is complete (after layout positions are calculated)
            InternalAddVertex(it, vc);
        }

        GenerateVertexLabels();

        if (forceVisPropRecovery)
            ReapplyVertexVisualProperties();
        //assign graph
        LogicCore.Graph = graph;
    }

    #endregion

    #region RelayoutGraph()

    private CancellationTokenSource? _layoutCancellationSource;

    /// <summary>
    /// Gets or sets if visual graph should be updated if graph is filtered.
    /// Remove all visuals with no keys in data graph and add all visuals that has keys in data graph.
    /// Default value is True.
    /// </summary>
    public bool EnableVisualsRenewOnFiltering { get; set; } = true;

    protected virtual async ValueTask RelayoutGraph(CancellationToken cancellationToken)
    {
        Dictionary<TVertex, Size>? vertexSizes = null;
        IDictionary<TVertex, Point>? vertexPositions = null;
        IGXLogicCore<TVertex, TEdge, TGraph>? localLogicCore = null;

        await RunOnDispatcherThread(PreUpdate, cancellationToken);

        if (localLogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        if (vertexPositions is null || !localLogicCore.GenerateAlgorithmStorage(
                vertexSizes?.ToDictionary(s => s.Key, s => s.Value.ToGraphX()),
                vertexPositions.ToDictionary(s => s.Key, s => s.Value.ToGraphX())))
            return;

        //clear routing info
        localLogicCore.Graph.Edges.ForEach(a => a.RoutingPoints = null);

        var resultCoords = localLogicCore.Compute(cancellationToken);
        var t = Stopwatch.GetTimestamp();
        await RunOnDispatcherThread(Assign, cancellationToken);
        Debug.WriteLine("VIS: " + Stopwatch.GetElapsedTime(t));
        return;

        void Assign()
        {
            //setup vertex positions from result data
            foreach (var item in resultCoords)
            {
                if (!_vertexList.TryGetValue(item.Key, out var vc)) continue;
                vc.SetPosition(item.Value.X, item.Value.Y);
                vc.SetCurrentValue(PositioningCompleteProperty,
                    true); // Style can show vertexes with layout positions assigned
            }

            SetCurrentValue(LogicCoreProperty, localLogicCore);
            InvalidateMeasure();
            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        void PreUpdate()
        {
            if (LogicCore == null) return;

            //add missing visuals and remove old ones if graph is filtered to reflect filtering
            if (EnableVisualsRenewOnFiltering && (LogicCore.IsFiltered || LogicCore.IsFilterRemoved))
            {
                // Build membership sets once so removal/addition checks below are O(1)
                // instead of repeatedly scanning LogicCore.Graph.Edges/Vertices (which may not be index-backed).
                var dataEdges = new HashSet<TEdge>(LogicCore.Graph.Edges);
                var dataVertices = new HashSet<TVertex>(LogicCore.Graph.Vertices);

                //remove edge if it has been removed from data graph
                foreach (var a in _edgesList.Keys.ToList())
                {
                    if (!dataEdges.Contains(a)) RemoveEdge(a);
                }

                //remove vertex if it has been removed from data graph
                foreach (var a in _vertexList.Keys.ToList())
                {
                    if (!dataVertices.Contains(a)) RemoveVertex(a);
                }

                foreach (var v in dataVertices)
                {
                    if (!_vertexList.ContainsKey(v)) AddVertex(v, ControlFactory.CreateVertexControl(v));
                }

                foreach (var e in dataEdges)
                {
                    if (_edgesList.ContainsKey(e)) continue;
                    var source = _vertexList[e.Source];
                    var target = _vertexList[e.Target];
                    AddEdge(e, ControlFactory.CreateEdgeControl(source, target, e));
                }
            }

            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (LogicCore.AreVertexSizesNeeded())
                vertexSizes = GetVertexSizesAndPositions(out vertexPositions);
            else
                vertexPositions = GetVertexPositions();

            localLogicCore = LogicCore;
        }
    }

    /// <summary>
    /// Relayout graph using the same vertexes
    /// </summary>
    /// <param name="generateAllEdges">Generate all available edges for graph</param>
    /// <param name="cancellationToken"></param>
    public override async ValueTask RelayoutGraph(bool generateAllEdges = false,
        CancellationToken cancellationToken = default)
    {
        LogicCore?.PushFilters();
        await RelayoutGraphMain(generateAllEdges, cancellation: cancellationToken);
    }

    protected virtual async ValueTask RelayoutGraphMain(bool generateAllEdges = false, bool standalone = true,
        CancellationToken cancellation = default)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        if (LogicCore.AsyncAlgorithmCompute)
        {
            // Launch _relayoutGraph on a background thread using the task thread pool
            await await Task.Factory.StartNew(() => RelayoutGraph(cancellation), cancellation);
        }
        else
        {
            await RelayoutGraph(cancellation);
        }

        await FinishUpRelayoutGraph(generateAllEdges, standalone, cancellation);
    }

    protected virtual async ValueTask FinishUpRelayoutGraph(bool generateAllEdges, bool standalone,
        CancellationToken cancellationToken)
    {
        await RunOnDispatcherThread(() =>
        {
            if (generateAllEdges)
            {
                if (_edgesList.Count == 0)
                {
                    GenerateAllEdgesInternal();
                    if (EnableVisualPropsRecovery) ReapplyEdgeVisualProperties();
                }
                else UpdateAllEdges();
            }

            if (!standalone)
            {
                if (EnableVisualPropsRecovery) ReapplyVertexVisualProperties();
                OnGenerateGraphFinished();
            }
            else
            {
                OnRelayoutFinished();
            }
        }, cancellationToken);
    }

    #region WPF/METRO threading stuff

    private static async ValueTask RunOnDispatcherThread(Action action, CancellationToken cancellation)
    {
        var dispatcher = Dispatcher.UIThread;
        if (dispatcher.CheckAccess())
            action(); // On UI thread already, so make a direct call
        else await dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellation);
    }


    private static void UnwrapAndRethrow(AggregateException ex)
    {
        if (ex.InnerExceptions.Count == 1)
        {
            var innerException = ex.InnerExceptions[0];
            innerException.PreserveStackTrace();
            throw innerException;
        }

        // It's truly an aggregate exception, so throw as is
        ex.PreserveStackTrace();
        throw ex;
    }

    #endregion

    #endregion

    /// <summary>
    /// Cancel all undergoing async calculations
    /// </summary>
    public void CancelRelayout()
    {
        _layoutCancellationSource?.Cancel();
        _layoutCancellationSource?.Dispose();
        _layoutCancellationSource = null;
    }

    /// <summary>
    /// Generate visual graph
    /// </summary>
    /// <param name="graph">Data graph</param>
    /// <param name="generateAllEdges">Generate all available edges for graph</param>
    /// <param name="dataContextToDataItem">Sets visual edge and vertex controls DataContext property to vertex data item of the control (Allows prop binding in xaml templates)</param>
    /// <param name="cancellation"></param>
    public virtual async ValueTask GenerateGraph(TGraph graph, bool generateAllEdges = true,
        bool dataContextToDataItem = true, CancellationToken cancellation = default)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized! (Is NULL)");
        if (LogicCore.Graph == null)
            throw new InvalidDataException(
                "GraphArea.GenerateGraph() -> LogicCore.Graph property is null while trying to generate graph!");
        LogicCore.PushFilters();
        if (AutoAssignMissingDataId)
            AutoresolveIds(false, graph);
        if (!LogicCore.IsCustomLayout)
            PreloadVertexes(graph, dataContextToDataItem);
        await RelayoutGraphMain(generateAllEdges, false, cancellation);
    }

    /// <summary>
    /// Generate visual graph using Graph property (it must be set before this method is called)
    /// </summary>
    /// <param name="generateAllEdges">Generate all available edges for graph</param>
    /// <param name="dataContextToDataItem">Sets visual edge and vertex controls DataContext property to vertex data item of the control (Allows prop binding in xaml templates)</param>
    /// <param name="cancellation"></param>
    public virtual async ValueTask GenerateGraph(bool generateAllEdges = true, bool dataContextToDataItem = true,
        CancellationToken cancellation = default)
    {
        await GenerateGraph(LogicCore!.Graph, generateAllEdges, dataContextToDataItem, cancellation);
    }

    public void AutoresolveEntitiesId()
    {
        AutoresolveIds(true);
    }

    protected virtual void AutoresolveIds(bool includeEdgeIds, TGraph? graph = null)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        graph ??= LogicCore.Graph;
        if (graph == null) return;

        DataIdsCollection.Clear();
        _dataIdCounter = 1;

        // First, rebuild data ID collection for all vertices and edges that already have assigned IDs.
        foreach (var item in graph.Vertices.Where(a => a.ID != -1))
        {
            var added = DataIdsCollection.Add(item.ID);
            Debug.Assert(added,
                $"Duplicate ID '{item.ID}' found while adding a vertex ID during rebuild of data ID collection.");
        }

        // Generate unique IDs for all vertices and edges that don't already have a unique ID.
        foreach (var item in graph.Vertices.Where(a => a.ID == -1))
            item.ID = GetNextUniqueId(true);
        if (includeEdgeIds)
            AutoresolveEdgeIds(graph);
    }

    protected virtual void AutoresolveEdgeIds(TGraph? graph = null)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");
        graph ??= LogicCore.Graph;
        if (graph == null) return;

        EdgeDataIdsCollection.Clear();
        _edgeDataIdCounter = 1;
        foreach (var item in graph.Edges.Where(a => a.ID != -1))
        {
            var added = EdgeDataIdsCollection.Add(item.ID);
            Debug.Assert(added,
                $"Duplicate ID '{item.ID}' found while adding an edge ID during rebuild of data ID collection.");
        }

        foreach (var item in graph.Edges.Where(a => a.ID == -1))
            item.ID = GetNextUniqueId(false);
    }
}
