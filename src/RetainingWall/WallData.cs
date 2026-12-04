using System;
using System.Collections.Generic;

namespace CivilRetainingWall
{
    // Handles, rather than ObjectIds, are stable across DWG close/reopen. Lengths are drawing units.
    public sealed class WallData
    {
        public int Version { get; set; } = 1;
        public string Id { get; set; }
        public string Baseline { get; set; }
        public string BaseSurface { get; set; }
        public string TopSurface { get; set; }
        public double WallWidth { get; set; }
        public double FootingWidth { get; set; }
        public double FootingDepth { get; set; }
        public double Height { get; set; }
        public double BaseOffset { get; set; }
        public double TopOffset { get; set; }
        public double SampleInterval { get; set; }
        public string DisplayUnit { get; set; }
        public double UnitsPerDisplayUnit { get; set; }
        public List<string> Outputs { get; set; } = new List<string>();
    }

    internal static class Validation
    {
        public static void Check(WallData w)
        {
            if (w == null || w.Version != 1 || string.IsNullOrWhiteSpace(w.Id) ||
                string.IsNullOrWhiteSpace(w.Baseline)) throw new InvalidOperationException("Invalid or unsupported wall record.");
            Positive(w.WallWidth, "Wall width");
            Positive(w.FootingWidth, "Footing width");
            Positive(w.FootingDepth, "Footing depth");
            Positive(w.Height, "Height");
            Positive(w.SampleInterval, "Sample interval");
            Positive(w.UnitsPerDisplayUnit, "Unit scale");
            Finite(w.BaseOffset, "Base offset");
            Finite(w.TopOffset, "Top offset");
            if (w.FootingWidth < w.WallWidth) throw new InvalidOperationException("Footing width must be at least wall width.");
            if (w.DisplayUnit != "m" && w.DisplayUnit != "ft") throw new InvalidOperationException("Invalid display unit in wall record.");
            if (w.Outputs == null) throw new InvalidOperationException("Invalid output list in wall record.");
        }
        private static void Finite(double x, string label)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) throw new InvalidOperationException(label + " must be finite.");
        }
        private static void Positive(double x, string label)
        {
            Finite(x, label);
            if (x <= 0) throw new InvalidOperationException(label + " must be positive.");
        }
    }
}
