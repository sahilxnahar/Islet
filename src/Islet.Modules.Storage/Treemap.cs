// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.Modules.Storage;

/// <summary>
/// Divides a rectangle among amounts, each getting as much area as it is of the whole.
///
/// The "squarified" way of Bruls, Huizing and van Wijk: rows are filled along the shorter side for
/// as long as that makes their pieces squarer, because a square can be compared and labelled and
/// a sliver cannot.
/// </summary>
internal static class Treemap
{
    /// <param name="weights">Biggest first. Nothing and less than nothing get no area.</param>
    /// <returns>One for each, in the same order.</returns>
    internal static Rect[] Divide(IReadOnlyList<long> weights, Rect into)
    {
        var places = new Rect[weights.Count];
        var total = 0.0;
        foreach (var weight in weights) total += Math.Max(0, weight);
        if (total <= 0 || into.Width <= 0 || into.Height <= 0) return places;

        var scale = into.Width * into.Height / total;
        var (left, top, width, height) = (into.X, into.Y, into.Width, into.Height);
        for (var first = 0; first < weights.Count;)
        {
            var side = Math.Min(width, height);
            double sum = 0, worst = double.PositiveInfinity;
            var end = first;
            while (end < weights.Count)
            {
                var area = Math.Max(0, weights[end]) * scale;
                if (area <= 0) break;
                var next = Worst(Math.Max(0, weights[first]) * scale, area, sum + area, side);
                if (next > worst) break;
                worst = next;
                sum += area;
                end++;
            }

            // Only nothing is left.
            if (end == first) break;

            // The last row takes what there is, so that rounding leaves no gap at the edge.
            var deep = end == weights.Count || weights[end] <= 0 ? Math.Max(width, height) : sum / side;
            var along = 0.0;
            for (var i = first; i < end; i++)
            {
                var length = side * (Math.Max(0, weights[i]) * scale / sum);
                places[i] = width >= height
                    ? new Rect(left, top + along, deep, length)
                    : new Rect(left + along, top, length, deep);
                along += length;
            }

            if (width >= height) (left, width) = (left + deep, Math.Max(0, width - deep));
            else (top, height) = (top + deep, Math.Max(0, height - deep));
            first = end;
        }

        return places;
    }

    /// <summary>How far from square the worst piece of a row would be. Only its biggest and its smallest can be.</summary>
    private static double Worst(double biggest, double smallest, double sum, double side)
    {
        var square = side * side;
        return Math.Max(square * biggest / (sum * sum), sum * sum / (square * smallest));
    }
}
