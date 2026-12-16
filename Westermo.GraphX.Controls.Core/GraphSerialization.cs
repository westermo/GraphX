using System;
using System.Collections.Generic;
using Westermo.GraphX.Common.Exceptions;
using Westermo.GraphX.Common.Interfaces;
using Westermo.GraphX.Common.Models;

namespace Westermo.GraphX.Controls.Core;

/// <summary>
/// Reads the serializable visual state of UI vertex and edge controls. Implement as a struct so calls are
/// devirtualised.
/// </summary>
public interface IGraphSerializationAccessor<in TVertexControl, in TEdgeControl>
{
    /// <summary>Gets the vertex control position.</summary>
    Measure.Point GetVertexPosition(TVertexControl control);

    /// <summary>Gets whether the vertex control is visible.</summary>
    bool IsVertexVisible(TVertexControl control);

    /// <summary>Gets whether the vertex control has a label attached.</summary>
    bool VertexHasLabel(TVertexControl control);

    /// <summary>Gets whether the edge control is visible.</summary>
    bool IsEdgeVisible(TEdgeControl control);

    /// <summary>Gets whether the edge control has at least one label attached.</summary>
    bool EdgeHasLabel(TEdgeControl control);
}

/// <summary>
/// Receives the vertices and edges restored by
/// <see cref="GraphSerialization.Rebuild{TVertex,TEdge,TTarget}"/>, creating the matching UI controls and adding
/// the data objects to the graph. Implement as a struct so calls are devirtualised.
/// </summary>
public interface IGraphRebuildTarget<in TVertex, in TEdge>
{
    /// <summary>Restores a vertex.</summary>
    void AddVertex(GraphSerializationData item, TVertex vertex);

    /// <summary>Restores an edge whose source and target have already been re-linked to restored vertices.</summary>
    void AddEdge(GraphSerializationData item, TEdge edge);
}

/// <summary>
/// Framework-independent part of graph layout serialization: building the serialization records from the
/// graph area's data-to-control maps, and restoring them (vertices first, then edges re-linked by vertex ID).
/// </summary>
public static class GraphSerialization
{
    /// <summary>
    /// Builds serialization records for all vertices (always first) and then all edges.
    /// </summary>
    /// <exception cref="GX_InvalidDataException">A vertex or edge has no ID assigned (-1).</exception>
    public static List<GraphSerializationData> Extract<TVertex, TEdge, TVertexControl, TEdgeControl, TAccessor>(
        Dictionary<TVertex, TVertexControl> vertices, Dictionary<TEdge, TEdgeControl> edges, TAccessor accessor)
        where TVertex : IIdentifiableGraphDataObject
        where TEdge : IIdentifiableGraphDataObject
        where TAccessor : struct, IGraphSerializationAccessor<TVertexControl, TEdgeControl>
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(edges);

        var result = new List<GraphSerializationData>(vertices.Count + edges.Count);
        foreach (var pair in vertices)
        {
            if (pair.Key.ID == -1)
                throw new GX_InvalidDataException(
                    "ExtractSerializationData() -> All vertex datas must have positive unique ID!");
            result.Add(new GraphSerializationData
            {
                Position = accessor.GetVertexPosition(pair.Value),
                Data = pair.Key,
                IsVisible = accessor.IsVertexVisible(pair.Value),
                HasLabel = accessor.VertexHasLabel(pair.Value)
            });
        }

        foreach (var pair in edges)
        {
            if (pair.Key.ID == -1)
                throw new GX_InvalidDataException(
                    "ExtractSerializationData() -> All edge datas must have positive unique ID!");
            result.Add(new GraphSerializationData
            {
                Position = new Measure.Point(),
                Data = pair.Key,
                IsVisible = accessor.IsEdgeVisible(pair.Value),
                HasLabel = accessor.EdgeHasLabel(pair.Value)
            });
        }

        return result;
    }

    /// <summary>
    /// Restores all vertex records and then all edge records from <paramref name="data"/>. Edge endpoints are
    /// re-linked to the restored vertex instances with the same ID (the first restored vertex wins on duplicate
    /// IDs) before <see cref="IGraphRebuildTarget{TVertex,TEdge}.AddEdge"/> is called.
    /// </summary>
    /// <exception cref="GX_SerializationException">An edge references a vertex ID that was not restored.</exception>
    public static void Rebuild<TVertex, TEdge, TTarget>(IEnumerable<GraphSerializationData> data, TTarget target)
        where TVertex : class, IGraphXVertex
        where TEdge : class, IGraphXEdge<TVertex>
        where TTarget : struct, IGraphRebuildTarget<TVertex, TEdge>
    {
        ArgumentNullException.ThrowIfNull(data);
        var items = data as IReadOnlyList<GraphSerializationData> ?? [.. data];

        var vertexById = new Dictionary<long, TVertex>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Data is not TVertex vertex) continue;
            target.AddVertex(item, vertex);
            vertexById.TryAdd(vertex.ID, vertex);
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Data is not TEdge edge) continue;
            // Resolve both endpoints before mutating the edge so a failure leaves the caller's edge untouched.
            // Source/Target are non-nullable by contract but may be null in malformed data.
            var source = (TVertex?)edge.Source;
            var targetRef = (TVertex?)edge.Target;
            if (source == null || !vertexById.TryGetValue(source.ID, out var sourceVertex))
                throw MissingEndpoint(edge, "source", source);
            if (targetRef == null || !vertexById.TryGetValue(targetRef.ID, out var targetVertex))
                throw MissingEndpoint(edge, "target", targetRef);
            edge.Source = sourceVertex;
            edge.Target = targetVertex;
            target.AddEdge(item, edge);
        }
    }

    private static GX_SerializationException MissingEndpoint(IIdentifiableGraphDataObject edge, string end,
        IIdentifiableGraphDataObject? vertex) =>
        new(vertex == null
            ? $"Rebuild() -> Edge {edge.ID} has no {end} vertex."
            : $"Rebuild() -> Edge {edge.ID} references {end} vertex {vertex.ID}, which was not restored.");
}
