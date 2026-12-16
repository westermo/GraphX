using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QuikGraph;
using TUnit.Core.Executors;
using Westermo.GraphX.Controls.Avalonia.Tests;
using Westermo.GraphX.Logic.Models;

namespace Westermo.GraphX.Controls.Tests;

/// <summary>
/// Verifies that vertex movement marks connected edges dirty and that the geometry/label work
/// runs once per frame instead of once per X/Y change and per endpoint.
/// </summary>
[TestExecutor<STAThreadExecutor>]
public class EndpointEdgeUpdateTests
{
    private sealed class CountingEdgeControl(VertexControl source, VertexControl target, object edge)
        : EdgeControl(source, target, edge)
    {
        public int PrepareCount;
        public Action? OnPrepare;
        public FrameworkElement? SelfLoopIndicatorForTest => SelfLoopIndicator;

        /// <summary>Current geometry without flushing pending updates (unlike <see cref="GetLineGeometry"/>).</summary>
        public string? RawGeometry => Linegeometry?.ToString();

        public void AddLabel(IEdgeLabelControl label) => EdgeLabelControls.Add(label);

        public override void PrepareEdgePath(bool useCurrentCoords = false,
            Measure.Point[]? externalRoutingPoints = null, bool updateLabel = true)
        {
            PrepareCount++;
            OnPrepare?.Invoke();
            base.PrepareEdgePath(useCurrentCoords, externalRoutingPoints, updateLabel);
        }
    }

    private sealed class TrackingEdgeLabel(Func<Point> getPosition) : IEdgeLabelControl
    {
        public bool AlignToEdge { get; set; }
        public bool ShowLabel { get; set; } = true;
        public double LabelVerticalOffset { get; set; }
        public double LabelHorizontalOffset { get; set; }
        public double Angle { get; set; }
        public Point Position { get; private set; }

        public void UpdatePosition() => Position = getPosition();
        public void UpdateLayout() { }
        public void Show() { }
        public void Hide() { }
        public Rect GetSize() => Rect.Empty;
        public void SetSize(Rect size) { }
        public void Dispose() { }
    }

    private static (GraphArea<TVertex, TEdge, BidirectionalGraph<TVertex, TEdge>> area, VertexControl v1,
        VertexControl v2, TEdge edge, CountingEdgeControl ec) CreateArea(bool attachToArea = true)
    {
        var g = new BidirectionalGraph<TVertex, TEdge>();
        var a = new TVertex("A");
        var b = new TVertex("B");
        g.AddVertex(a);
        g.AddVertex(b);
        var e = new TEdge(a, b);
        g.AddEdge(e);

        var area = new GraphArea<TVertex, TEdge, BidirectionalGraph<TVertex, TEdge>>
        {
            LogicCore = new GXLogicCore<TVertex, TEdge, BidirectionalGraph<TVertex, TEdge>> { Graph = g },
            Width = 500,
            Height = 400
        };
        area.PreloadVertexes();
        var v1 = area.VertexList[a];
        var v2 = area.VertexList[b];
        foreach (var (vc, x) in new[] { (v1, 50.0), (v2, 250.0) })
        {
            vc.Width = 40;
            vc.Height = 30;
            vc.SetPosition(x, 80);
            BaseHelpers.EnsureVertexTemplate(vc);
        }

        var ec = new CountingEdgeControl(v1, v2, e);
        if (attachToArea) ec.RootArea = area;
        BaseHelpers.EnsureEdgeTemplate(ec);
        if (attachToArea) area.AddEdge(e, ec);
        ec.UpdateEdge();
        ec.PrepareCount = 0;
        return (area, v1, v2, e, ec);
    }

    /// <summary>Lets the dispatcher run one render frame (and anything queued before idle).</summary>
    private static void PumpFrame() =>
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(() => { }));

    /// <summary>
    /// Pumps frames until <paramref name="condition"/> holds. A Rendering subscription made during a
    /// frame is serviced by WPF's next timer-scheduled frame, which a single idle pump may not reach.
    /// </summary>
    private static void PumpFramesUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            PumpFrame();
            Thread.Sleep(5);
        }
    }

    private static (GraphArea<TVertex, TEdge, BidirectionalGraph<TVertex, TEdge>> area, VertexControl vertex,
        CountingEdgeControl edgeControl) CreateSelfLoopArea()
    {
        var graph = new BidirectionalGraph<TVertex, TEdge>();
        var vertexData = new TVertex("A");
        graph.AddVertex(vertexData);
        var edgeData = new TEdge(vertexData, vertexData);
        graph.AddEdge(edgeData);

        var area = new GraphArea<TVertex, TEdge, BidirectionalGraph<TVertex, TEdge>>
        {
            LogicCore = new GXLogicCore<TVertex, TEdge, BidirectionalGraph<TVertex, TEdge>> { Graph = graph },
            Width = 500,
            Height = 400
        };
        area.PreloadVertexes();
        var vertex = area.VertexList[vertexData];
        vertex.Width = 40;
        vertex.Height = 30;
        vertex.SetPosition(50, 80);
        BaseHelpers.EnsureVertexTemplate(vertex);

        var edgeControl = new CountingEdgeControl(vertex, vertex, edgeData)
        {
            RootArea = area,
            SelfLoopIndicatorOffset = new Point(4, 6)
        };
        var template = new ControlTemplate(typeof(EdgeControl));
        var root = new FrameworkElementFactory(typeof(Grid));
        root.AppendChild(new FrameworkElementFactory(typeof(System.Windows.Shapes.Path)) { Name = "PART_edgePath" });
        var indicator = new FrameworkElementFactory(typeof(Border)) { Name = "PART_SelfLoopedEdge" };
        indicator.SetValue(FrameworkElement.WidthProperty, 12.0);
        indicator.SetValue(FrameworkElement.HeightProperty, 10.0);
        root.AppendChild(indicator);
        template.VisualTree = root;
        edgeControl.Template = template;
        edgeControl.ApplyTemplate();
        area.AddEdge(edgeData, edgeControl);
        edgeControl.UpdateEdge();
        edgeControl.PrepareCount = 0;
        return (area, vertex, edgeControl);
    }

    [Test]
    public async Task MovingBothEndpoints_UpdatesEdgeOncePerFrame()
    {
        var (_, v1, v2, _, ec) = CreateArea();

        // Four X/Y changes across both endpoints used to trigger four synchronous full updates.
        v1.SetPosition(60, 120);
        v2.SetPosition(300, 140);
        await Assert.That(ec.PrepareCount).IsEqualTo(0);

        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);

        // Idle frames do no further work.
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
    }

    [Test]
    public async Task DeferredSelfLoopUpdate_ArrangesIndicatorAtCurrentVertexPosition()
    {
        var (_, vertex, edgeControl) = CreateSelfLoopArea();
        var indicator = edgeControl.SelfLoopIndicatorForTest!;
        indicator.Arrange(new Rect(1, 2, indicator.DesiredSize.Width, indicator.DesiredSize.Height));

        vertex.SetPosition(100, 150);
        PumpFrame();

        var offset = VisualTreeHelper.GetOffset(indicator);
        await Assert.That(offset.X).IsEqualTo(100 + edgeControl.SelfLoopIndicatorOffset.X - indicator.DesiredSize.Width);
        await Assert.That(offset.Y).IsEqualTo(150 + edgeControl.SelfLoopIndicatorOffset.Y - indicator.DesiredSize.Height);
    }

    [Test]
    public async Task RenderingDrivenMovement_FlushesEveryFrameAfterInitialSubscription()
    {
        var (_, v1, _, _, ec) = CreateArea();
        var renderingCount = 0;
        void MoveVertexOnRendering(object? sender, EventArgs e)
        {
            renderingCount++;
            if (renderingCount <= 5)
                v1.SetPosition(50 + renderingCount, 80 + renderingCount);
        }

        // This handler runs before the area subscribes during the first Rendering event. Its first move
        // therefore has an unavoidable one-frame delay; subsequent moves should flush in that same frame.
        CompositionTarget.Rendering += MoveVertexOnRendering;
        try
        {
            PumpFramesUntil(() => renderingCount >= 5);
            await Assert.That(ec.PrepareCount).IsEqualTo(4);

            // The next idle frame releases the retained hook without doing extra edge work.
            PumpFramesUntil(() => renderingCount >= 6);
            await Assert.That(ec.PrepareCount).IsEqualTo(4);
        }
        finally
        {
            CompositionTarget.Rendering -= MoveVertexOnRendering;
        }
    }

    [Test]
    public async Task FlushedGeometry_MatchesImmediateUpdate()
    {
        var (_, v1, v2, _, ec) = CreateArea();
        v1.SetPosition(60, 120);
        v2.SetPosition(300, 140);
        PumpFrame();
        var deferred = ec.GetLineGeometry()!.ToString();

        ec.UpdateEdge();
        await Assert.That(ec.GetLineGeometry()!.ToString()).IsEqualTo(deferred);
        await Assert.That(ec.TargetEndpoint!.Value.X).IsGreaterThan(250);
    }

    [Test]
    public async Task SynchronousAccessor_FlushesPendingUpdate()
    {
        var (_, _, v2, _, ec) = CreateArea();
        var before = ec.TargetEndpoint;

        v2.SetPosition(350, 200);
        var after = ec.TargetEndpoint;
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
        await Assert.That(after).IsNotEqualTo(before);

        // The frame flush must not redo the work.
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
    }

    [Test]
    public async Task MousePointerPath_IsNotOverwrittenByPendingUpdate()
    {
        var (_, v1, _, _, ec) = CreateArea();
        v1.SetPosition(70, 90);

        // Edge dragging draws the interactive path in the same dispatcher turn as the endpoint move.
        ec.PrepareEdgePathFromMousePointer();
        var mousePath = ec.RawGeometry;
        await Assert.That(ec.PrepareCount).IsEqualTo(1);

        // The frame flush must not replace the mouse path with the source-to-target geometry.
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
        await Assert.That(ec.RawGeometry).IsEqualTo(mousePath);
    }

    [Test]
    public async Task ExplicitUpdate_SupersedesPendingUpdate()
    {
        var (_, v1, _, _, ec) = CreateArea();
        v1.SetPosition(70, 90);
        ec.UpdateEdge();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);

        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
    }

    [Test]
    public async Task ExplicitUpdateThenMoveBeforeFlush_QueuesOnlyOneEntry()
    {
        var (_, v1, _, _, ec) = CreateArea();
        v1.SetPosition(70, 90);
        ec.UpdateEdge();

        v1.SetPosition(80, 100);
        var reentered = false;
        ec.OnPrepare = () =>
        {
            if (reentered) return;
            reentered = true;
            v1.SetPosition(90, 110);
        };

        PumpFramesUntil(() => ec.PrepareCount >= 2);
        await Assert.That(ec.PrepareCount).IsEqualTo(2);

        PumpFramesUntil(() => ec.PrepareCount >= 3);
        await Assert.That(ec.PrepareCount).IsEqualTo(3);
    }

    [Test]
    public async Task GeometryReadThenMoveBeforeFlush_QueuesOnlyOneEntry()
    {
        var (_, v1, _, _, ec) = CreateArea();
        v1.SetPosition(70, 90);
        ec.GetLineGeometry();

        v1.SetPosition(80, 100);
        PumpFramesUntil(() => ec.PrepareCount >= 2);
        await Assert.That(ec.PrepareCount).IsEqualTo(2);
    }

    [Test]
    public async Task UpdateWithoutLabels_RefreshesLabelWhenEndpointUpdateIsPending()
    {
        var (_, _, v2, _, ec) = CreateArea();
        var label = new TrackingEdgeLabel(() => ec.TargetEndpoint!.Value);
        ec.AddLabel(label);
        ec.UpdateEdge();
        var previousPosition = label.Position;
        ec.PrepareCount = 0;

        v2.SetPosition(350, 200);
        ec.UpdateEdge(updateLabel: false);

        await Assert.That(label.Position).IsNotEqualTo(previousPosition);
        await Assert.That(ec.PrepareCount).IsEqualTo(1);

        // The direct update consumes the pending frame work instead of scheduling a duplicate.
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
    }

    [Test]
    public async Task ExportUsingZoomControlSurface_FlushesPendingUpdateBeforeCapture()
    {
        var (area, v1, _, _, ec) = CreateArea();
        v1.SetPosition(70, 90);
        var file = Path.Combine(AppContext.BaseDirectory, $"export-{Guid.NewGuid():N}.png");
        try
        {
            // This mode skips SetPrintMode, and bitmap capture never services the frame callback.
            area.ExportAsImage(file, Common.Enums.ImageType.PNG, useZoomControlSurface: true);
            await Assert.That(ec.PrepareCount).IsEqualTo(1);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public async Task EdgeRemovedWhilePending_IsNotUpdated()
    {
        var (area, v1, _, e, ec) = CreateArea();
        v1.SetPosition(70, 90);
        area.RemoveEdge(e);

        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(0);
    }

    [Test]
    public async Task EdgeWithoutRootArea_UpdatesSynchronously()
    {
        var (_, v1, _, _, ec) = CreateArea(attachToArea: false);
        v1.SetPosition(70, 90);
        // Detached edges keep the legacy synchronous behavior (X and Y each trigger an update).
        await Assert.That(ec.PrepareCount).IsEqualTo(2);
    }

    [Test]
    public async Task EdgeDetachedWhilePending_UpdatesSynchronouslyOnNextMove()
    {
        var (_, v1, _, _, ec) = CreateArea();
        v1.SetPosition(70, 90);
        await Assert.That(ec.PrepareCount).IsEqualTo(0);

        // Detaching before the frame flush must not leave the stale pending flag swallowing later moves.
        ec.RootArea = null!;
        v1.SetPosition(90, 110);
        await Assert.That(ec.PrepareCount).IsEqualTo(2);
    }

    [Test]
    public async Task EdgeHiddenBeforeFlush_RefreshesWhenShownAgain()
    {
        var (_, _, v2, _, ec) = CreateArea();
        // EdgeControl defaults to updating hidden edges; opt out to exercise the skipped-while-hidden path.
        ec.IsHiddenEdgesUpdated = false;
        v2.SetPosition(350, 200);

        // Hidden before the frame flush: the flush must keep the edge stale instead of dropping the move.
        ec.Visibility = Visibility.Collapsed;
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(0);

        ec.Visibility = Visibility.Visible;
        PumpFramesUntil(() => ec.PrepareCount >= 1);
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
        var refreshed = ec.RawGeometry;
        ec.UpdateEdge();
        await Assert.That(ec.RawGeometry).IsEqualTo(refreshed);
    }

    [Test]
    public async Task MoveDuringFlush_IsProcessedOnNextFrame()
    {
        var (_, v1, _, _, ec) = CreateArea();
        var reentered = false;
        ec.OnPrepare = () =>
        {
            if (reentered) return;
            reentered = true;
            // Reentrant move from within the flush must be queued, not lost or run recursively.
            v1.SetPosition(90, 100);
        };

        v1.SetPosition(70, 90);
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(1);
        PumpFramesUntil(() => ec.PrepareCount >= 2);
        // Give a misbehaving implementation the chance to loop; it must settle at exactly two updates.
        PumpFrame();
        await Assert.That(ec.PrepareCount).IsEqualTo(2);
        var deferred = ec.GetLineGeometry()!.ToString();
        ec.UpdateEdge();
        await Assert.That(ec.GetLineGeometry()!.ToString()).IsEqualTo(deferred);
    }

    [Test]
    public async Task ThrowingEdgeUpdate_ReschedulesUnprocessedEdges()
    {
        var (area, v1, v2, edgeData, throwingEdge) = CreateArea();
        var nextEdgeData = new TEdge(edgeData.Source, edgeData.Target);
        var nextEdge = new CountingEdgeControl(v1, v2, nextEdgeData);
        BaseHelpers.EnsureEdgeTemplate(nextEdge);
        area.AddEdge(nextEdgeData, nextEdge);
        nextEdge.UpdateEdge();
        nextEdge.PrepareCount = 0;

        throwingEdge.OnPrepare = () => throw new InvalidOperationException("Expected test failure.");
        v1.SetPosition(70, 90);

        var flush = typeof(GraphAreaBase).GetMethod("FlushPendingEndpointEdgeUpdates",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var threw = false;
        try
        {
            flush.Invoke(area, null);
        }
        catch (System.Reflection.TargetInvocationException exception)
            when (exception.InnerException is InvalidOperationException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
        await Assert.That(nextEdge.PrepareCount).IsEqualTo(0);

        // The failed synchronous flush removed its frame hook. The later dirty edge must be queued again.
        throwingEdge.OnPrepare = null;
        v1.SetPosition(80, 100);
        PumpFramesUntil(() => nextEdge.PrepareCount > 0);

        await Assert.That(nextEdge.PrepareCount).IsEqualTo(1);
    }
}
