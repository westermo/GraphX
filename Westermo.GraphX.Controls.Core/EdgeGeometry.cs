using System;

namespace Westermo.GraphX.Controls.Core;

/// <summary>
/// Framework-independent edge geometry math shared by the WPF and Avalonia edge controls.
/// </summary>
public static class EdgeGeometry
{
    /// <summary>
    /// Returns <paramref name="sourceCenter"/> shifted perpendicular to the source-to-target direction by
    /// <paramref name="sideDistance"/>, which is where a parallel edge with that offset starts.
    /// </summary>
    /// <param name="sourceCenter">Center of the vertex the offset point belongs to.</param>
    /// <param name="targetCenter">Center of the opposite vertex.</param>
    /// <param name="sideDistance">Signed perpendicular offset.</param>
    public static Measure.Point GetParallelOffset(Measure.Point sourceCenter, Measure.Point targetCenter,
        double sideDistance)
    {
        var dx = targetCenter.X - sourceCenter.X;
        var dy = targetCenter.Y - sourceCenter.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        // Coincident centers have no direction to offset along; dividing by zero would produce NaN coordinates.
        if (length == 0)
            return sourceCenter;
        return new Measure.Point(
            sourceCenter.X + sideDistance * (dy / length),
            sourceCenter.Y - sideDistance * (dx / length));
    }
}
