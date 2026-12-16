using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Westermo.GraphX.Measure;
using Westermo.GraphX.Common.Interfaces;
using QuikGraph;

namespace Westermo.GraphX.Logic.Algorithms.EdgeRouting;

public class PathFinderEdgeRouting<TVertex, TEdge, TGraph> : EdgeRoutingAlgorithmBase<TVertex, TEdge, TGraph>
    where TGraph : class, IMutableBidirectionalGraph<TVertex, TEdge>
    where TEdge : class, IGraphXEdge<TVertex>
    where TVertex : class, IGraphXVertex
{

    public PathFinderEdgeRouting(TGraph graph, IDictionary<TVertex, Point> vertexPositions, IDictionary<TVertex, Rect> vertexSizes, IEdgeRoutingParameters parameters = null)
        : base(graph, vertexPositions, vertexSizes, parameters)
    {
        if (parameters is PathFinderEdgeRoutingParameters)
        {
            var prms = parameters as PathFinderEdgeRoutingParameters;
            _horizontalGs = prms.HorizontalGridSize;
            _verticalGs = prms.VerticalGridSize;
            _sideAreaOffset = prms.SideGridOffset;
            _useDiagonals = prms.UseDiagonals;
            _pathAlgo = prms.PathFinderAlgorithm;
            _punishChangeDirection = prms.PunishChangeDirection;
            _useHeavyDiagonals = prms.UseHeavyDiagonals;
            _pfHeuristic = prms.Heuristic;
            _useTieBreaker = prms.UseTieBreaker;
        }
    }
         
    public override void UpdateVertexData(TVertex vertex, Point position, Rect size)
    {
        VertexPositions[vertex] = position;
        VertexSizes[vertex] = size;
    }

    public override Point[] ComputeSingle(TEdge edge)
    {
        CalculateBounds(CancellationToken.None);
        CalculateMatrix(CancellationToken.None);
        SetupPathFinder();
        ComputeER(edge, CancellationToken.None);
        return EdgeRoutes.TryGetValue(edge, out Point[] value) ? value : null;
    }

    public override void Compute(CancellationToken cancellationToken)
    {
        if(VertexPositions == null || VertexPositions.Count < 3) return;
        CalculateBounds(cancellationToken);

        EdgeRoutes.Clear();

        CalculateMatrix(cancellationToken);
        SetupPathFinder();


        foreach (var item in Graph.Edges)
            ComputeER(item, cancellationToken);
    }

    private Point _minPoint = new(double.PositiveInfinity, double.PositiveInfinity);
    private Point _maxPoint = new(double.NegativeInfinity, double.NegativeInfinity);
    private readonly double _horizontalGs = 100;
    private readonly double _verticalGs = 100;
    private readonly double _sideAreaOffset = 500;
    private readonly bool _useDiagonals = true;
    private readonly double _vertexSafeDistance = 30;
    private readonly bool _punishChangeDirection;
    private readonly bool _useHeavyDiagonals;
    private readonly int _pfHeuristic = 2;
    private readonly bool _useTieBreaker;
    private readonly int _searchLimit = 50000;
    private readonly PathFindAlgorithm _pathAlgo = PathFindAlgorithm.Manhattan;

    private MatrixItem[,] _resMatrix;
    private List<MatrixItem> _validPoints;
    private PathFinder _pathFinder;


    #region Setup pathfinder
    private void SetupPathFinder()
    {
        _pathFinder = new PathFinder(_resMatrix);
        _pathFinder.Diagonals = _useDiagonals;
        _pathFinder.HeuristicEstimate = _pfHeuristic;
        _pathFinder.HeavyDiagonals = _useHeavyDiagonals;
        _pathFinder.PunishChangeDirection = _punishChangeDirection;
        _pathFinder.TieBreaker = _useTieBreaker;
        _pathFinder.SearchLimit = _searchLimit;

        _pathFinder.Formula = _pathAlgo switch
        {
            PathFindAlgorithm.Manhattan => HeuristicFormula.Manhattan,
            PathFindAlgorithm.MaxDXDY => HeuristicFormula.MaxDXDY,
            PathFindAlgorithm.Euclidean => HeuristicFormula.Euclidean,
            PathFindAlgorithm.EuclideanNoSQR => HeuristicFormula.EuclideanNoSQR,
            PathFindAlgorithm.DiagonalShortCut => HeuristicFormula.DiagonalShortCut,
            PathFindAlgorithm.Custom1 => HeuristicFormula.Custom1,
            _ => throw new Exception("setupPathFinder() -> Unknown formula!"),
        };
    }
    #endregion

    /// <summary>
    /// Recomputes the bounding box of all vertex positions. Bounds are always reset so that
    /// repeated computations reflect the current positions rather than accumulating old extremes.
    /// </summary>
    private void CalculateBounds(CancellationToken cancellationToken)
    {
        _minPoint = new Point(double.PositiveInfinity, double.PositiveInfinity);
        _maxPoint = new Point(double.NegativeInfinity, double.NegativeInfinity);
        foreach (var item in VertexPositions.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            _minPoint.X = Math.Min(item.X, _minPoint.X);
            _minPoint.Y = Math.Min(item.Y, _minPoint.Y);
            _maxPoint.X = Math.Max(item.X, _maxPoint.X);
            _maxPoint.Y = Math.Max(item.Y, _maxPoint.Y);
        }
    }

    #region Calculate matrix
    private void CalculateMatrix(CancellationToken cancellationToken)
    {
        var tl = new Point(_minPoint.X - _sideAreaOffset, _minPoint.Y - _sideAreaOffset);
        var br = new Point(_maxPoint.X + _sideAreaOffset, _maxPoint.Y + _sideAreaOffset);

        var hCount = (int)((br.X - tl.X) / _horizontalGs) + 1;
        var vCount = (int)((br.Y - tl.Y) / _verticalGs) + 1;

        _resMatrix = new MatrixItem[hCount, vCount];
        _validPoints = [];

        // Inflate each vertex rectangle by the safe distance once, instead of once per grid cell.
        var obstacles = new Rect[VertexSizes.Count];
        var index = 0;
        foreach (var size in VertexSizes.Values)
            obstacles[index++] = new Rect(size.X - _vertexSafeDistance, size.Y - _vertexSafeDistance,
                size.Width + _vertexSafeDistance, size.Height + _vertexSafeDistance);

        //get the intersection matrix
        for (var i = 0; i < hCount; i++)
        {
            for (var j = 0; j < vCount; j++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pt = new Point(tl.X + _horizontalGs * i, tl.Y + _verticalGs * j);
                var item = new MatrixItem(pt, IsOverlapped(pt, obstacles), i, j);
                _resMatrix[i, j] = item;
                if (!item.IsIntersected) _validPoints.Add(item);
            }
        }
    }
    #endregion

    private void ComputeER(TEdge item, CancellationToken cancellationToken)
    {
        var startPt = GetClosestPoint(_validPoints, VertexPositions[item.Source]);
        var endPt = GetClosestPoint(_validPoints, VertexPositions[item.Target]);
        var lst = _pathFinder.FindPath(startPt, endPt);

        if (lst == null) return;
        var ptlst = new List<Point>();
        foreach (var pt in lst)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var mi = _resMatrix[pt.X, pt.Y];
            ptlst.Add(mi.Point);
        }
        if (EdgeRoutes.ContainsKey(item))
            EdgeRoutes[item] = [.. ptlst];
        else EdgeRoutes.Add(new KeyValuePair<TEdge,Point[]>(item, [.. ptlst]));
    }

    private static bool IsOverlapped(Point pt, Rect[] obstacles)
    {
        var trect = new Rect(pt.X, pt.Y, 2, 2);
        foreach (var rect in obstacles)
            if (rect.IntersectsWith(trect)) return true;
        return false;
    }

    private static Point GetClosestPoint(List<MatrixItem> points, Point pt)
    {
        // Single linear scan; strict '<' keeps the first item on ties, matching the previous stable sort.
        MatrixItem closest = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var mi in points)
        {
            if (mi.Point == pt) continue;
            var distance = GetFakeDistance(pt, mi.Point);
            if (closest != null && !(distance < bestDistance)) continue;
            closest = mi;
            bestDistance = distance;
        }
        if (closest == null) throw new Exception("GetClosestPoint() -> Can't find one!");
        return new Point(closest.PlaceX, closest.PlaceY);
    }

    private static double GetFakeDistance(Point source, Point target)
    {
        var dx = target.X - source.X; var dy = target.Y - source.Y;
        return dx * dx + dy * dy;
    }
}