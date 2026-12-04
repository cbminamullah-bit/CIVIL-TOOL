using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace CivilRetainingWall
{
    internal static class WallBuilder
    {
        private const int MaxSegments = 1000;
        private sealed class Station
        {
            public Point3d Point;
            public double Nx, Ny, Base, Top;
        }

        // The caller owns the document lock and transaction. No source entity is opened for write.
        internal static void Regenerate(Database db, Transaction tr, WallData wall)
        {
            Validation.Check(wall);
            ObjectId sourceId = WallStore.Resolve(db, wall.Baseline);
            if (sourceId.IsNull || sourceId.IsErased) throw new InvalidOperationException("The original baseline is missing or erased.");
            var curve = tr.GetObject(sourceId, OpenMode.ForRead) as Curve;
            if (!(curve is Polyline) && !(curve is Polyline3d)) throw new InvalidOperationException("Baseline must be a 2D or 3D polyline.");
            if (curve.Closed) throw new InvalidOperationException("Closed baselines are not supported.");
            var baseSurface = GetSurface(db, tr, wall.BaseSurface, "base");
            var topSurface = GetSurface(db, tr, wall.TopSurface, "top");
            var stations = GetStations(curve, wall, baseSurface, topSurface);

            // Verify ownership of every surviving output before erasing anything. The transaction
            // rolls back both deletions and creations if any loft or record write fails.
            var old = new List<Entity>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string handle in wall.Outputs)
            {
                if (!seen.Add(handle)) throw new InvalidOperationException("Duplicate output handle in wall record; regeneration cancelled.");
                ObjectId id = WallStore.Resolve(db, handle);
                if (id.IsNull || id.IsErased) continue;
                var entity = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (entity == null || WallStore.GetTag(entity) != wall.Id || id == sourceId)
                    throw new InvalidOperationException("An output no longer belongs to this wall; regeneration cancelled.");
                old.Add(entity);
            }
            WallStore.EnsureApp(db, tr);
            EnsureLayer(db, tr, "RW-WALL");
            EnsureLayer(db, tr, "RW-FOUNDATION");
            var model = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var handles = new List<string>();
            for (int i = 0; i < stations.Count - 1; i++)
            {
                AppendSolid(model, tr, wall.Id, stations[i], stations[i + 1], wall.WallWidth, 0, "RW-WALL", handles);
                AppendSolid(model, tr, wall.Id, stations[i], stations[i + 1], wall.FootingWidth, wall.FootingDepth, "RW-FOUNDATION", handles);
            }
            foreach (var entity in old) { entity.UpgradeOpen(); entity.Erase(); }
            wall.Outputs = handles;
            WallStore.Write(db, tr, wall);
        }

        private static object GetSurface(Database db, Transaction tr, string handle, string label)
        {
            if (string.IsNullOrEmpty(handle)) return null;
            if (!CivilSurfaceResolver.Available)
                throw new InvalidOperationException("The " + label + " target requires Civil 3D, which is not loaded in this session.");
            var id = WallStore.Resolve(db, handle);
            if (id.IsNull || id.IsErased) throw new InvalidOperationException("The " + label + " target surface is missing or erased.");
            var surface = tr.GetObject(id, OpenMode.ForRead);
            if (!CivilSurfaceResolver.IsSurface(surface)) throw new InvalidOperationException("The " + label + " target is not a Civil 3D surface.");
            return surface;
        }

        private static List<Station> GetStations(Curve curve, WallData wall, object baseSurface, object topSurface)
        {
            double length = curve.GetDistanceAtParameter(curve.EndParam);
            if (double.IsNaN(length) || double.IsInfinity(length) || length <= 1e-9) throw new InvalidOperationException("Baseline has zero or invalid length.");
            double count = Math.Ceiling(length / wall.SampleInterval);
            if (count > MaxSegments) throw new InvalidOperationException("Sampling would exceed 1,000 segments; increase the interval.");
            var distances = new List<double> { 0, length };
            for (int i = 1; i < (int)count; i++) distances.Add(length * i / count);
            // Preserve every polyline vertex as well as regularly spaced samples.
            for (double p = Math.Ceiling(curve.StartParam); p < curve.EndParam; p++)
                distances.Add(curve.GetDistanceAtParameter(p));
            distances.Sort();
            var unique = new List<double>();
            double tolerance = Math.Max(length * 1e-10, 1e-9);
            foreach (double d in distances) if (unique.Count == 0 || d - unique[unique.Count - 1] > tolerance) unique.Add(d);
            if (unique.Count - 1 > MaxSegments) throw new InvalidOperationException("Baseline vertices and sampling exceed 1,000 segments.");
            var result = new List<Station>();
            foreach (double d in unique)
            {
                Point3d point = curve.GetPointAtDist(d);
                double b = baseSurface == null ? point.Z : Elevation(baseSurface, point, d, "base");
                b += wall.BaseOffset;
                double top = topSurface == null ? b + wall.Height : Elevation(topSurface, point, d, "top") + wall.TopOffset;
                if (!IsFinite(b) || !IsFinite(top) || top - b <= tolerance)
                    throw new InvalidOperationException("Wall top must be above its base at station " + d.ToString("G6") + ".");
                result.Add(new Station { Point = point, Base = b, Top = top });
            }
            var directions = new List<Tuple<double, double>>();
            for (int i = 0; i < result.Count - 1; i++)
            {
                double dx = result[i + 1].Point.X - result[i].Point.X;
                double dy = result[i + 1].Point.Y - result[i].Point.Y;
                double l = Math.Sqrt(dx * dx + dy * dy);
                if (l <= tolerance) throw new InvalidOperationException("Baseline has a vertical or coincident segment in plan.");
                directions.Add(Tuple.Create(dx / l, dy / l));
            }
            for (int i = 0; i < result.Count; i++)
            {
                var prev = directions[Math.Max(0, i - 1)];
                var next = directions[Math.Min(directions.Count - 1, i)];
                double dot = prev.Item1 * next.Item1 + prev.Item2 * next.Item2;
                if (dot < -0.5) throw new InvalidOperationException("Baseline turns more than 120 degrees at a station; simplify it before generating a wall.");
                double x = prev.Item1 + next.Item1, y = prev.Item2 + next.Item2;
                double len = Math.Sqrt(x * x + y * y);
                result[i].Nx = -y / len; result[i].Ny = x / len;
            }
            return result;
        }
        private static bool IsFinite(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        private static double Elevation(object surface, Point3d p, double station, string label)
        {
            try { return CivilSurfaceResolver.FindElevationAtXY(surface, p.X, p.Y); }
            catch (System.Exception ex)
            { throw new InvalidOperationException("Cannot sample " + label + " surface at station " + station.ToString("G6") + ". Check surface coverage.", ex); }
        }
        private static void EnsureLayer(Database db, Transaction tr, string name)
        {
            var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (table.Has(name)) return;
            table.UpgradeOpen();
            var layer = new LayerTableRecord { Name = name };
            table.Add(layer); tr.AddNewlyCreatedDBObject(layer, true);
        }
        private static Point3d[] ProfilePoints(Station s, double width, double depth)
        {
            double lower = depth == 0 ? s.Base : s.Base - depth;
            double upper = depth == 0 ? s.Top : s.Base;
            double x = s.Nx * width / 2, y = s.Ny * width / 2;
            return new[] {
                new Point3d(s.Point.X - x, s.Point.Y - y, lower),
                new Point3d(s.Point.X + x, s.Point.Y + y, lower),
                new Point3d(s.Point.X + x, s.Point.Y + y, upper),
                new Point3d(s.Point.X - x, s.Point.Y - y, upper)
            };
        }

        // CreateLoftedSolid is most reliable with Region cross-sections. Build a planar
        // Region from four Line segments for each rectangular station profile.
        private static Region ProfileRegion(Station s, double width, double depth)
        {
            Point3d[] pts = ProfilePoints(s, width, depth);
            var lines = new List<Line>();
            var curves = new DBObjectCollection();
            try
            {
                for (int i = 0; i < pts.Length; i++)
                {
                    var line = new Line(pts[i], pts[(i + 1) % pts.Length]);
                    lines.Add(line);
                    curves.Add(line);
                }
                DBObjectCollection created = Region.CreateFromCurves(curves);
                Region result = null;
                foreach (DBObject obj in created)
                {
                    var region = obj as Region;
                    if (result == null && region != null) result = region;
                    else obj.Dispose();
                }
                if (result == null) throw new InvalidOperationException("Station profile did not form a planar region.");
                return result;
            }
            finally
            {
                foreach (var line in lines) line.Dispose();
                curves.Dispose();
            }
        }

        private static void AppendSolid(BlockTableRecord model, Transaction tr, string id, Station a, Station b,
                                        double width, double depth, string layer, List<string> handles)
        {
            using (var first = ProfileRegion(a, width, depth))
            using (var second = ProfileRegion(b, width, depth))
            using (var solid = new Solid3d())
            using (var options = new LoftOptionsBuilder { Ruled = true, NoTwist = true }.ToLoftOptions())
            {
                solid.SetDatabaseDefaults();
                solid.CreateLoftedSolid(new Entity[] { first, second }, new Entity[0], null, options);
                solid.Layer = layer;
                model.AppendEntity(solid);
                tr.AddNewlyCreatedDBObject(solid, true);
                WallStore.Tag(solid, id);
                handles.Add(solid.Handle.ToString());
            }
        }
    }
}
