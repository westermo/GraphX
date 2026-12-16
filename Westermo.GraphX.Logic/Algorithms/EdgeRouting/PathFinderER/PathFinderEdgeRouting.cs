using System;
using System.Collections.Generic;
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
         
    public override Point[] ComputeSingle(TEdge edge)
    {
        var grid = CalculateGrid(CancellationToken.None);
        if (_pathFinder == null || !_grid.Origin.Equals(grid.Origin) ||
            _grid.Columns != grid.Columns || _grid.Rows != grid.Rows || !TryRefreshObstacles())
            BuildGrid(grid, CancellationToken.None);

        ComputeER(edge, CancellationToken.None);
        return EdgeRoutes.TryGetValue(edge, out Point[] value) ? value : null;
    }

    public override void Compute(CancellationToken cancellationToken)
    {
        if(VertexPositions == null || VertexPositions.Count < 3) return;
        var grid = CalculateGrid(cancellationToken);

        EdgeRoutes.Clear();
        BuildGrid(grid, cancellationToken);

        foreach (var item in Graph.Edges)
            ComputeER(item, cancellationToken);
    }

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

    private (Point Origin, int Columns, int Rows) _grid;
    private MatrixItem[,] _resMatrix;
    private Rect[] _obstacles;
    private PathFinder _pathFinder;


    #region Setup pathfinder
    private PathFinder CreatePathFinder(MatrixItem[,] matrix)
    {
        return new PathFinder(matrix)
        {
            Diagonals = _useDiagonals,
            HeuristicEstimate = _pfHeuristic,
            HeavyDiagonals = _useHeavyDiagonals,
            PunishChangeDirection = _punishChangeDirection,
            TieBreaker = _useTieBreaker,
            SearchLimit = _searchLimit,
            Formula = _pathAlgo switch
            {
                PathFindAlgorithm.Manhattan => HeuristicFormula.Manhattan,
                PathFindAlgorithm.MaxDXDY => HeuristicFormula.MaxDXDY,
                PathFindAlgorithm.Euclidean => HeuristicFormula.Euclidean,
                PathFindAlgorithm.EuclideanNoSQR => HeuristicFormula.EuclideanNoSQR,
                PathFindAlgorithm.DiagonalShortCut => HeuristicFormula.DiagonalShortCut,
                PathFindAlgorithm.Custom1 => HeuristicFormula.Custom1,
                _ => throw new Exception("setupPathFinder() -> Unknown formula!"),
            },
        };
    }
    #endregion

    private (Point Origin, int Columns, int Rows) CalculateGrid(CancellationToken cancellationToken)
    {
        var min = new Point(double.PositiveInfinity, double.PositiveInfinity);
        var max = new Point(double.NegativeInfinity, double.NegativeInfinity);
        foreach (var item in VertexPositions.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            min.X = Math.Min(item.X, min.X);
            min.Y = Math.Min(item.Y, min.Y);
            max.X = Math.Max(item.X, max.X);
            max.Y = Math.Max(item.Y, max.Y);
        }

        var origin = new Point(min.X - _sideAreaOffset, min.Y - _sideAreaOffset);
        var end = new Point(max.X + _sideAreaOffset, max.Y + _sideAreaOffset);
        return (origin, (int)((end.X - origin.X) / _horizontalGs) + 1,
            (int)((end.Y - origin.Y) / _verticalGs) + 1);
    }

    private Rect GetObstacle(Rect size) => new(size.X - _vertexSafeDistance, size.Y - _vertexSafeDistance,
        size.Width + _vertexSafeDistance, size.Height + _vertexSafeDistance);

    private void BuildGrid((Point Origin, int Columns, int Rows) grid, CancellationToken cancellationToken)
    {
        var matrix = new MatrixItem[grid.Columns, grid.Rows];
        var obstacles = new Rect[VertexSizes.Count];
        var index = 0;
        foreach (var size in VertexSizes.Values)
            obstacles[index++] = GetObstacle(size);

        for (var i = 0; i < grid.Columns; i++)
        {
            for (var j = 0; j < grid.Rows; j++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pt = new Point(grid.Origin.X + _horizontalGs * i, grid.Origin.Y + _verticalGs * j);
                matrix[i, j] = new MatrixItem(pt, IsOverlapped(pt, obstacles), i, j);
            }
        }

        _pathFinder = CreatePathFinder(matrix);
        _grid = grid;
        _resMatrix = matrix;
        _obstacles = obstacles;
    }

    private bool TryRefreshObstacles()
    {
        // Callers can edit VertexSizes directly. Compare the obstacle sequence, falling back
        // to a rebuild if more than one entry changed (including when enumeration reordered).
        if (VertexSizes.Count != _obstacles.Length)
            return false;

        var changedIndex = -1;
        var changedObstacle = default(Rect);
        var index = 0;
        foreach (var size in VertexSizes.Values)
        {
            var obstacle = GetObstacle(size);
            if (!obstacle.Equals(_obstacles[index]))
            {
                if (changedIndex >= 0)
                    return false;

                changedIndex = index;
                changedObstacle = obstacle;
            }
            index++;
        }

        if (changedIndex >= 0)
        {
            var previousObstacle = _obstacles[changedIndex];
            _obstacles[changedIndex] = changedObstacle;
            RefreshFootprint(previousObstacle);
            RefreshFootprint(changedObstacle);
        }

        return true;
    }

    private void RefreshFootprint(Rect obstacle)
    {
        if (_grid.Columns == 0 || _grid.Rows == 0)
            return;

        // Use the same inclusive 2-by-2 cell intersection as a full build. A cell vacated
        // by this obstacle may still be blocked by a different one.
        for (var x = 0; x < _grid.Columns; x++)
        {
            var left = _resMatrix[x, 0].Point.X;
            if (left > obstacle.Right || left + 2 < obstacle.Left)
                continue;

            for (var y = 0; y < _grid.Rows; y++)
            {
                var item = _resMatrix[x, y];
                var cell = GetCell(item.Point);
                if (obstacle.IntersectsWith(cell))
                    item.IsIntersected = IsOverlapped(item.Point, _obstacles);
            }
        }
    }

    private void ComputeER(TEdge item, CancellationToken cancellationToken)
    {
        // A fully blocked grid has no endpoint candidate, which makes the edge unreachable.
        var lst = TryGetClosestPoint(VertexPositions[item.Source], out var startPt) &&
                  TryGetClosestPoint(VertexPositions[item.Target], out var endPt)
            ? _pathFinder.FindPath(startPt, endPt)
            : null;

        if (lst == null)
        {
            EdgeRoutes.Remove(item);
            return;
        }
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

    private static Rect GetCell(Point point) => new(point.X, point.Y, 2, 2);

    private static bool IsOverlapped(Point pt, Rect[] obstacles)
    {
        var trect = GetCell(pt);
        foreach (var rect in obstacles)
            if (rect.IntersectsWith(trect)) return true;
        return false;
    }

    private bool TryGetClosestPoint(Point pt, out Point result)
    {
        // Keep column-major grid order so equal distances select the same cell after an update.
        MatrixItem closest = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var mi in _resMatrix)
        {
            if (mi.IsIntersected || mi.Point == pt) continue;
            var distance = GetFakeDistance(pt, mi.Point);
            if (closest != null && !(distance < bestDistance)) continue;
            closest = mi;
            bestDistance = distance;
        }
        if (closest == null)
        {
            result = default;
            return false;
        }
        result = new Point(closest.PlaceX, closest.PlaceY);
        return true;
    }

    private static double GetFakeDistance(Point source, Point target)
    {
        var dx = target.X - source.X; var dy = target.Y - source.Y;
        return dx * dx + dy * dy;
    }
}