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
    #region Sizes operations

    /// <summary>
    /// Get vertex control sizes
    /// </summary>
    public Dictionary<TVertex, Size> GetVertexSizes()
    {
        //measure if needed and get all vertex sizes
        Measure(new USize(double.PositiveInfinity, double.PositiveInfinity));
        var vertexSizes = new Dictionary<TVertex, Size>(_vertexlist.Count);
        //go through the vertex presenters and get the actual layoutpositions
        foreach (var vc in _vertexlist)
        {
            if (IsExcluded(vc.Value)) continue;
            vertexSizes[vc.Key] = new Size(vc.Value.DesiredSize.Width, vc.Value.DesiredSize.Height);
        }

        return vertexSizes;
    }


    public Dictionary<TVertex, Size> GetVertexSizesAndPositions(
        out IDictionary<TVertex, Measure.Point> vertexPositions)
    {
        //measure if needed and get all vertex sizes
        Measure(new USize(double.PositiveInfinity, double.PositiveInfinity));
        var vertexSizes = new Dictionary<TVertex, Size>(_vertexlist.Count);
        vertexPositions = new Dictionary<TVertex, Measure.Point>(_vertexlist.Count);
        //go through the vertex presenters and get the actual layoutpositions
        foreach (var vc in _vertexlist)
        {
            if (IsExcluded(vc.Value)) continue;
            vertexSizes[vc.Key] = new Size(vc.Value.DesiredSize.Width, vc.Value.DesiredSize.Height);
            vertexPositions[vc.Key] = vc.Value.GetPositionGraphX();
        }

        return vertexSizes;
    }

    /// <summary>
    /// Returns all vertices positions list
    /// </summary>
    public Dictionary<TVertex, Measure.Point> GetVertexPositions()
    {
        var positions = new Dictionary<TVertex, Measure.Point>(_vertexlist.Count);
        foreach (var vc in _vertexlist)
        {
            if (IsExcluded(vc.Value)) continue;
            positions[vc.Key] = vc.Value.GetPositionGraphX();
        }

        return positions;
    }

    private static bool IsExcluded(VertexControl vc) =>
        ((IGraphXVertex)vc.Vertex!).SkipProcessing == ProcessingOptionEnum.Exclude;

    #endregion

    #region PreloadVertexes()

    /// <summary>
    /// For manual graph generation only!
    /// Generates visual objects for all vertices and edges w/o any algorithms. Objects are hidden by default. Optionaly, sets vertex coordinates.
    /// If there is any edge routing algorithm needed then it should be set before the call to this method.
    /// </summary>
    /// <param name="positions">Optional vertex positions</param>
    /// <param name="showObjectsIfPosSpecified">If True, all objects will be made visible when positions are specified</param>
    /// <param name="autoresolveIds">Automaticaly assign unique Ids to data objects. Can be vital for different GraphX logic parts such as parallel edges.</param>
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
                if (VertexList.TryGetValue(item.Key, out VertexControl? value))
                    value.SetPosition(item.Value);
                VertexList[item.Key].SetCurrentValue(PositioningCompleteProperty, true);
            }
        }

        UpdateLayout();
        RestoreAlgorithmStorage();
        GenerateAllEdges(positions != null ? Visibility.Visible : Visibility.Collapsed, false);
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

    private Task? _layoutTask;
    private CancellationTokenSource? _layoutCancellationSource;

    /// <summary>
    /// Gets or sets if visual graph should be updated if graph is filtered.
    /// Remove all visuals with no keys in data graph and add all visuals that has keys in data graph.
    /// Default value is True.
    /// </summary>
    public bool EnableVisualsRenewOnFiltering { get; set; } = true;

    protected virtual void RelayoutGraph(CancellationToken cancellationToken)
    {
        Dictionary<TVertex, Size>? vertexSizes = null;
        IDictionary<TVertex, Measure.Point>? vertexPositions = null;
        IGXLogicCore<TVertex, TEdge, TGraph>? localLogicCore = null;

        RunOnDispatcherThread(() =>
        {
            if (LogicCore == null) return;

            //add missing visuals and remove old ones if graph is filtered to reflect filtering
            if (EnableVisualsRenewOnFiltering && (LogicCore.IsFiltered || LogicCore.IsFilterRemoved))
            {
                //remove edge if it has been removed from data graph
                _edgeslist.Keys.ToList().ForEach(a =>
                {
                    if (!LogicCore.Graph.Edges.Contains(a))
                        RemoveEdge(a);
                });
                //remove vertex if it has been removed from data graph
                _vertexlist.Keys.ToList().ForEach(a =>
                {
                    if (!LogicCore.Graph.Vertices.Contains(a))
                        RemoveVertex(a);
                });

                LogicCore.Graph.Vertices.ForEach(v =>
                {
                    if (!_vertexlist.ContainsKey(v))
                        AddVertex(v, ControlFactory.CreateVertexControl(v));
                });

                LogicCore.Graph.Edges.ForEach(e =>
                {
                    if (_edgeslist.ContainsKey(e)) return;
                    var source = _vertexlist[e.Source];
                    var target = _vertexlist[e.Target];
                    AddEdge(e, ControlFactory.CreateEdgeControl(source, target, e));
                });
            }

            UpdateLayout(); //update layout so we can get actual control sizes

            if (LogicCore.AreVertexSizesNeeded())
                vertexSizes = GetVertexSizesAndPositions(out vertexPositions);
            else vertexPositions = GetVertexPositions();

            localLogicCore = LogicCore;
        });

        if (localLogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        if (!localLogicCore.GenerateAlgorithmStorage(vertexSizes, vertexPositions))
            return;

        //clear routing info
        localLogicCore.Graph.Edges.ForEach(a => a.RoutingPoints = null);

        var resultCoords = localLogicCore.Compute(cancellationToken);
        var t = DateTime.Now;
        RunOnDispatcherThread(() =>
        {
            if (MoveAnimation != null)
            {
                MoveAnimation.CleanupBaseData();
                MoveAnimation.Cleanup();
            }

            //setup vertex positions from result data
            foreach (var item in resultCoords)
            {
                if (!_vertexlist.TryGetValue(item.Key, out var vc)) continue;

                SetFinalX(vc, item.Value.X);
                SetFinalY(vc, item.Value.Y);

                if (MoveAnimation == null || double.IsNaN(GetX(vc)))
                    vc.SetPosition(item.Value.X, item.Value.Y, false);
                else MoveAnimation.AddVertexData(vc, item.Value);
                vc.SetCurrentValue(PositioningCompleteProperty,
                    true); // Style can show vertexes with layout positions assigned
            }

            if (MoveAnimation != null)
            {
                if (MoveAnimation.VertexStorage.Count > 0)
                    MoveAnimation.RunVertexAnimation();

                foreach (var item in _edgeslist.Values)
                    MoveAnimation.AddEdgeData(item);
                if (MoveAnimation.EdgeStorage.Count > 0)
                    MoveAnimation.RunEdgeAnimation();
            }

            SetCurrentValue(LogicCoreProperty, localLogicCore);
            UpdateLayout(); //update all changes
            Debug.WriteLine("VIS: " + (t - DateTime.Now));
        });
    }

    /// <summary>
    /// Relayout graph using the same vertexes
    /// </summary>
    /// <param name="generateAllEdges">Generate all available edges for graph</param>
    public override void RelayoutGraph(bool generateAllEdges = false)
    {
        LogicCore?.PushFilters();
        RelayoutGraphMain(generateAllEdges);
    }

    protected virtual void RelayoutGraphMain(bool generateAllEdges = false, bool standalone = true)
    {
        if (LogicCore == null)
            throw new GX_InvalidDataException("LogicCore -> Not initialized!");

        if (LogicCore.AsyncAlgorithmCompute)
        {
            CancelRelayout();

            _layoutCancellationSource = new CancellationTokenSource();

            // Launch _relayoutGraph on a background thread using the task thread pool
            _layoutTask = Task.Factory.StartNew(() => RelayoutGraph(_layoutCancellationSource.Token),
                    _layoutCancellationSource.Token)
                .ContinueWith(_ => // When finished, finish up the relayout on the UI thread
                {
                    RunOnDispatcherThread(() => FinishUpRelayoutGraph(generateAllEdges, standalone));
                }, _layoutCancellationSource.Token);
        }
        else
        {
            RelayoutGraph(CancellationToken.None);
            FinishUpRelayoutGraph(generateAllEdges, standalone);
        }
    }

    protected virtual void FinishUpRelayoutGraph(bool generateAllEdges, bool standalone)
    {
        if (generateAllEdges)
        {
            if (_edgeslist.Count == 0)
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
    }

    #region WPF/METRO threading stuff

    private void RunOnDispatcherThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher ?? Dispatcher;
        if (dispatcher.CheckAccess())
            action(); // On UI thread already, so make a direct call
        else
        {
            try
            {
                // Run through a task on the ui task scheduler. A dispatcher invoke will leave exceptions behind on the UI thread
                // and it will kill the application.
                Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.None, _uiTaskScheduler)
                    .Wait();
            }
            catch (AggregateException ex)
            {
                GraphArea<TVertex, TEdge, TGraph>.UnwrapAndRethrow(ex);
            }
        }
    }

    private T RunOnDispatcherThread<T>(Func<T> expr)
    {
        var dispatcher = Application.Current?.Dispatcher ?? Dispatcher;
        if (dispatcher.CheckAccess())
            return expr();

        try
        {
            // Run through a task on the ui task scheduler. A dispatcher invoke will leave exceptions behind on the UI thread
            // and it will kill the application.
            return Task.Factory.StartNew(expr, CancellationToken.None, TaskCreationOptions.None, _uiTaskScheduler)
                .Result;
        }
        catch (AggregateException ex)
        {
            GraphArea<TVertex, TEdge, TGraph>.UnwrapAndRethrow(ex);
            throw; // Just to make the compiler shut up about not returning a value.
        }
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

    // Faking "await" from C# 5 / .NET 4.5 - see here: http://blogs.msdn.com/b/pfxteam/archive/2010/05/04/10007499.aspx
    private static void Await(Task task)
    {
        var nestedFrame = new DispatcherFrame();
        task.ContinueWith(_ => nestedFrame.Continue = false);
        Dispatcher.PushFrame(nestedFrame);

        try
        {
            task.Wait();
        }
        catch (AggregateException ex)
        {
            GraphArea<TVertex, TEdge, TGraph>.UnwrapAndRethrow(ex);
        }
    }

    #endregion

    #endregion

    /// <summary>
    /// Cancel all undergoing async calculations
    /// </summary>
    public void CancelRelayout()
    {
        if (_layoutTask == null)
            return;

        _layoutCancellationSource!.Cancel();

        try
        {
            // Wait, but don't block the dispatcher, because the background task might be trying to execute on the UI thread.
            Await(_layoutTask);
        }
        catch (OperationCanceledException)
        {
            // This is expected if the task was indeed canceled
        }

        _layoutCancellationSource.Dispose();
        _layoutCancellationSource = null;
        _layoutTask = null;
    }

    /// <summary>
    /// Generate visual graph
    /// </summary>
    /// <param name="graph">Data graph</param>
    /// <param name="generateAllEdges">Generate all available edges for graph</param>
    /// <param name="dataContextToDataItem">Sets visual edge and vertex controls DataContext property to vertex data item of the control (Allows prop binding in xaml templates)</param>
    public virtual void GenerateGraph(TGraph graph, bool generateAllEdges = true, bool dataContextToDataItem = true)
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
        RelayoutGraphMain(generateAllEdges, false);
    }

    /// <summary>
    /// Generate visual graph using Graph property (it must be set before this method is called)
    /// </summary>
    /// <param name="generateAllEdges">Generate all available edges for graph</param>
    /// <param name="dataContextToDataItem">Sets visual edge and vertex controls DataContext property to vertex data item of the control (Allows prop binding in xaml templates)</param>
    public virtual void GenerateGraph(bool generateAllEdges = true, bool dataContextToDataItem = true)
    {
        GenerateGraph(LogicCore!.Graph, generateAllEdges, dataContextToDataItem);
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
