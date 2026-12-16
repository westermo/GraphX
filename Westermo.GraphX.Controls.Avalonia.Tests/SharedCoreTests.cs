using QuikGraph;
using Westermo.GraphX.Common.Enums;
using Westermo.GraphX.Common.Exceptions;
using Westermo.GraphX.Common.Models;
using Westermo.GraphX.Controls.Core;

namespace Westermo.GraphX.Controls.Avalonia.Tests;

/// <summary>
/// Tests for the framework-independent logic in Westermo.GraphX.Controls.Core that both the WPF and the
/// Avalonia GraphArea delegate to.
/// </summary>
public class SharedCoreTests
{
    private class V(string name) : VertexBase
    {
        public override string ToString() => name;
    }

    private class E(V s, V t) : EdgeBase<V>(s, t);

    /// <summary>Plain stand-in for a UI edge control.</summary>
    private sealed class View(string name, bool canBeParallel = true)
    {
        public string Name { get; } = name;
        public bool CanBeParallel { get; } = canBeParallel;
        public bool IsParallel { get; set; }
        public int Offset { get; set; }
        public int Writes { get; set; }
    }

    private readonly struct Accessor(bool markSingleEdgesParallel) : IParallelEdgeAccessor<View>
    {
        public bool CanBeParallel(View view) => view.CanBeParallel;

        public bool MarkSingleEdgesParallel => markSingleEdgesParallel;

        public void ClearParallel(View view)
        {
            if (!view.IsParallel) return;
            view.IsParallel = false;
            view.Writes++;
        }

        public void SetParallel(View view, int offset)
        {
            if (view.IsParallel && view.Offset == offset) return;
            view.IsParallel = true;
            view.Offset = offset;
            view.Writes++;
        }
    }

    private static (V a, V b) Pair() => (new V("A") { ID = 1 }, new V("B") { ID = 2 });

    [Test]
    public async Task ParallelEdgeLayout_AssignsAlternatingOffsets_AndMirrorsReverseEdges()
    {
        var (a, b) = Pair();
        var ab1 = new View("ab1");
        var ab2 = new View("ab2");
        var ba = new View("ba");
        var edges = new Dictionary<E, View> { [new E(a, b)] = ab1, [new E(a, b)] = ab2, [new E(b, a)] = ba };

        new ParallelEdgeLayout<V, E, View>().Update(edges, 10, default(Accessor));

        // Odd group: centre line, then -10 and +10. The reverse edge mirrors its +10 slot to -10, which in the
        // reverse direction lies on the opposite side of ab2.
        await Assert.That(ab1.Offset).IsEqualTo(0);
        await Assert.That(ab2.Offset).IsEqualTo(-10);
        await Assert.That(ba.Offset).IsEqualTo(-10);
        await Assert.That(ab1.IsParallel && ab2.IsParallel && ba.IsParallel).IsTrue();
    }

    [Test]
    public async Task ParallelEdgeLayout_MovesConnectionPointEdgesToEnd_KeepingOtherOrder()
    {
        var (a, b) = Pair();
        var withCp = new View("cp");
        var first = new View("first");
        var second = new View("second");
        var edges = new Dictionary<E, View>
        {
            [new E(a, b) { SourceConnectionPointId = 1 }] = withCp,
            [new E(a, b)] = first,
            [new E(a, b)] = second,
        };

        new ParallelEdgeLayout<V, E, View>().Update(edges, 10, default(Accessor));

        // Two edges without connection points form an even group (+5, -5); the connection point edge comes last.
        await Assert.That(first.Offset).IsEqualTo(5);
        await Assert.That(second.Offset).IsEqualTo(-5);
        await Assert.That(withCp.Offset).IsEqualTo(15);
    }

    [Test]
    public async Task ParallelEdgeLayout_ClearsSingleAndExcludedEdges_AndSkipsUnchangedWrites()
    {
        var (a, b) = Pair();
        var c = new V("C") { ID = 3 };
        var single = new View("single") { IsParallel = true };
        var excluded = new View("excluded", canBeParallel: false) { IsParallel = true };
        var p1 = new View("p1");
        var p2 = new View("p2");
        var edges = new Dictionary<E, View>
        {
            [new E(a, c)] = single,
            [new E(c, b)] = excluded,
            [new E(a, b)] = p1,
            [new E(a, b)] = p2,
        };
        var layout = new ParallelEdgeLayout<V, E, View>();

        layout.Update(edges, 10, default(Accessor));
        layout.Update(edges, 10, default(Accessor));

        await Assert.That(single.IsParallel).IsFalse();
        await Assert.That(excluded.IsParallel).IsFalse();
        // The second, identical pass must not touch edges whose state did not change.
        await Assert.That(p1.Writes).IsEqualTo(1);
        await Assert.That(p2.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task ParallelEdgeLayout_MarksSingleEdgesParallel_WhenAccessorRequestsIt()
    {
        var (a, b) = Pair();
        var c = new V("C") { ID = 3 };
        var plain = new View("plain");
        var withCp = new View("cp");
        var bothCps = new View("both") { IsParallel = true };
        var edges = new Dictionary<E, View>
        {
            [new E(a, b)] = plain,
            [new E(a, c) { SourceConnectionPointId = 1 }] = withCp,
            [new E(b, c) { SourceConnectionPointId = 1, TargetConnectionPointId = 2 }] = bothCps,
        };

        // WPF mode: lone edges stay parallel (as before the shared core), so a lone edge with one connection
        // point keeps its endpoint projection. Edges with both connection points are still excluded.
        new ParallelEdgeLayout<V, E, View>().Update(edges, 10, new Accessor(markSingleEdgesParallel: true));

        await Assert.That(plain.IsParallel).IsTrue();
        await Assert.That(plain.Offset).IsEqualTo(0);
        await Assert.That(withCp.IsParallel).IsTrue();
        await Assert.That(bothCps.IsParallel).IsFalse();
    }

    [Test]
    public async Task GraphRelations_NeighboursAreDistinct_AndSelfLoopEdgeIsReportedOnce()
    {
        var (a, b) = Pair();
        var graph = new BidirectionalGraph<V, E>();
        graph.AddVerticesAndEdge(new E(a, b));
        graph.AddVerticesAndEdge(new E(b, a));
        var loop = new E(a, a);
        graph.AddVerticesAndEdge(loop);
        var vertexControls = graph.Vertices.ToDictionary(v => v, v => v.ToString());
        var edgeControls = graph.Edges.ToDictionary(e => e, e => $"{e.Source}{e.Target}");

        var neighbours = new List<string>();
        GraphRelations.CollectNeighbourControls(graph, a, EdgesType.All, vertexControls, neighbours);
        var connected = new List<string>();
        GraphRelations.CollectEdgeControls(graph, a, EdgesType.All, edgeControls, connected);

        await Assert.That(string.Join(",", neighbours)).IsEqualTo("B,A");
        await Assert.That(connected.Count(e => e == "AA")).IsEqualTo(1);
        await Assert.That(connected.Count).IsEqualTo(3);
    }

    private readonly struct RebuildTarget(List<V> vertices, List<E> edges) : IGraphRebuildTarget<V, E>
    {
        public void AddVertex(GraphSerializationData item, V vertex) => vertices.Add(vertex);
        public void AddEdge(GraphSerializationData item, E edge) => edges.Add(edge);
    }

    [Test]
    public async Task GraphSerialization_Rebuild_RelinksEdgesToRestoredVerticesById()
    {
        var (a, b) = Pair();
        // The edge references different instances that only share the IDs with the restored vertices.
        var edge = new E(new V("a'") { ID = 1 }, new V("b'") { ID = 2 });
        var data = new[]
        {
            new GraphSerializationData { Data = edge },
            new GraphSerializationData { Data = a },
            new GraphSerializationData { Data = b },
        };
        var vertices = new List<V>();
        var edges = new List<E>();

        GraphSerialization.Rebuild<V, E, RebuildTarget>(data, new RebuildTarget(vertices, edges));

        await Assert.That(vertices.Count).IsEqualTo(2);
        await Assert.That(edges.Single().Source).IsSameReferenceAs(a);
        await Assert.That(edges.Single().Target).IsSameReferenceAs(b);
    }

    [Test]
    public async Task GraphSerialization_Rebuild_ThrowsWhenEdgeVertexIsMissing()
    {
        var (a, b) = Pair();
        // The source is restorable, the target is not; neither endpoint may be overwritten on failure.
        var source = new V("a'") { ID = a.ID };
        var edge = new E(source, b) { ID = 7 };
        var data = new[] { new GraphSerializationData { Data = a }, new GraphSerializationData { Data = edge } };

        var ex = await Assert.That(() => GraphSerialization.Rebuild<V, E, RebuildTarget>(data, new RebuildTarget([], [])))
            .Throws<GX_SerializationException>();
        await Assert.That(ex!.Message).Contains("Edge 7").And.Contains($"target vertex {b.ID}");
        await Assert.That(edge.Source).IsSameReferenceAs(source);
        await Assert.That(edge.Target).IsSameReferenceAs(b);
    }

    [Test]
    public async Task GraphSerialization_Rebuild_ThrowsSerializationExceptionWhenEdgeEndpointIsNull()
    {
        var (a, _) = Pair();
        var edge = new E(null!, a) { ID = 3 };
        var data = new[] { new GraphSerializationData { Data = a }, new GraphSerializationData { Data = edge } };

        var ex = await Assert.That(() => GraphSerialization.Rebuild<V, E, RebuildTarget>(data, new RebuildTarget([], [])))
            .Throws<GX_SerializationException>();
        await Assert.That(ex!.Message).Contains("Edge 3 has no source vertex");
        await Assert.That(edge.Target).IsSameReferenceAs(a);
    }

    [Test]
    public async Task GraphDataIdAllocator_KeepsExistingIds_AndFillsGaps()
    {
        var items = new[] { new V("x") { ID = 1 }, new V("y"), new V("z") { ID = 3 }, new V("w") };
        var allocator = new GraphDataIdAllocator();

        allocator.ResolveIds(items, true, allocator.NextId);

        await Assert.That(string.Join(",", items.Select(i => i.ID))).IsEqualTo("1,2,3,4");
        await Assert.That(allocator.EdgeIds.Count).IsEqualTo(0);
    }

    [Test]
    public async Task GraphDataIdAllocator_AssignsIds_ForSingleUseSequence()
    {
        var items = new[] { new V("x") { ID = 2 }, new V("y"), new V("z") };
        var allocator = new GraphDataIdAllocator();

        // Iterator that throws if enumerated more than once.
        var enumerated = false;
        IEnumerable<V> SingleUse()
        {
            if (enumerated) throw new InvalidOperationException("Sequence enumerated twice.");
            enumerated = true;
            foreach (var item in items) yield return item;
        }

        allocator.ResolveIds(SingleUse(), true, allocator.NextId);

        await Assert.That(string.Join(",", items.Select(i => i.ID))).IsEqualTo("2,1,3");
    }

    [Test]
    public async Task GraphDataIdAllocator_RegistersIds_FromCustomFactory()
    {
        var items = new[] { new V("x") };
        var allocator = new GraphDataIdAllocator();

        // Custom factory that does not register the IDs it hands out.
        allocator.ResolveIds(items, true, _ => 1);

        await Assert.That(items[0].ID).IsEqualTo(1);
        await Assert.That(allocator.NextId(true)).IsEqualTo(2);
    }

    [Test]
    public async Task VertexSelection_AppliesBehaviourRules()
    {
        var selection = new HashSet<string> { "A" };

        // AlwaysSelected: the only selected vertex cannot be deselected.
        await Assert.That(VertexSelection.ApplyClick(selection, "A", VertexSelectionBehavior.AlwaysSelected, false, false))
            .IsEqualTo(VertexSelectionChange.None);
        // Multiple: Shift extends, clicking a selected vertex keeps the group, Ctrl toggles off.
        await Assert.That(VertexSelection.ApplyClick(selection, "B", VertexSelectionBehavior.Multiple, false, true))
            .IsEqualTo(VertexSelectionChange.Selected);
        await Assert.That(VertexSelection.ApplyClick(selection, "A", VertexSelectionBehavior.Multiple, false, false))
            .IsEqualTo(VertexSelectionChange.None);
        await Assert.That(selection.Count).IsEqualTo(2);
        await Assert.That(VertexSelection.ApplyClick(selection, "A", VertexSelectionBehavior.Multiple, true, false))
            .IsEqualTo(VertexSelectionChange.Deselected);
        // Clicking an unselected vertex without modifiers replaces the selection.
        await Assert.That(VertexSelection.ApplyClick(selection, "C", VertexSelectionBehavior.Multiple, false, false))
            .IsEqualTo(VertexSelectionChange.Replaced);
        await Assert.That(string.Join(",", selection)).IsEqualTo("C");
    }

    [Test]
    public async Task EdgeGeometry_GetParallelOffset_ShiftsPerpendicular_AndHandlesCoincidentCenters()
    {
        // Horizontal edge: the offset is purely vertical.
        var shifted = EdgeGeometry.GetParallelOffset(new Measure.Point(0, 0), new Measure.Point(10, 0), 5);
        await Assert.That(shifted.X).IsEqualTo(0d);
        await Assert.That(shifted.Y).IsEqualTo(-5d);

        // Coincident centers have no direction; the source center is returned instead of NaN.
        var same = EdgeGeometry.GetParallelOffset(new Measure.Point(3, 4), new Measure.Point(3, 4), 5);
        await Assert.That(same.X).IsEqualTo(3d);
        await Assert.That(same.Y).IsEqualTo(4d);
    }
}
