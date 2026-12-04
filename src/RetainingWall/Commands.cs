using System;
using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(CivilRetainingWall.Commands))]
[assembly: ExtensionApplication(typeof(CivilRetainingWall.Plugin))]

namespace CivilRetainingWall
{
    public sealed class Commands
    {
        [CommandMethod("RWALLCREATE", CommandFlags.Modal)]
        public void Create()
        {
            Run(doc =>
            {
                var ed = doc.Editor;
                var p = new PromptEntityOptions("\nSelect open baseline polyline: ");
                p.SetRejectMessage("\nSelect a 2D or 3D polyline.");
                p.AddAllowedClass(typeof(Polyline), true); p.AddAllowedClass(typeof(Polyline3d), true);
                var selected = ed.GetEntity(p); Require(selected.Status);
                var unit = GetUnits(ed);
                var wall = new WallData { Id = "W" + Guid.NewGuid().ToString("N"), Baseline = selected.ObjectId.Handle.ToString(),
                    DisplayUnit = unit.Item1, UnitsPerDisplayUnit = unit.Item2,
                    WallWidth = 0.5 * unit.Item2, FootingWidth = 1.0 * unit.Item2, FootingDepth = 0.3 * unit.Item2,
                    Height = 1.5 * unit.Item2, SampleInterval = 2.0 * unit.Item2 };
                if (unit.Item1 == "ft") { wall.WallWidth = 1.5 * unit.Item2; wall.FootingWidth = 3 * unit.Item2; wall.FootingDepth = unit.Item2; wall.Height = 5 * unit.Item2; wall.SampleInterval = 6 * unit.Item2; }
                Configure(ed, wall);
                using (doc.LockDocument())
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                { WallBuilder.Regenerate(doc.Database, tr, wall); tr.Commit(); }
                ed.WriteMessage("\nCreated wall {0} with {1} solids. Use RWALLEDIT or RWALLINFO on a solid.", wall.Id, wall.Outputs.Count);
            });
        }

        [CommandMethod("RWALLEDIT", CommandFlags.Modal)]
        public void Edit()
        {
            Run(doc =>
            {
                string id = SelectWall(doc);
                WallData wall;
                using (var tr = doc.Database.TransactionManager.StartTransaction()) wall = WallStore.Read(doc.Database, tr, id);
                doc.Editor.WriteMessage("\nEditing {0}; dimensions in {1}.", id, wall.DisplayUnit);
                Configure(doc.Editor, wall);
                using (doc.LockDocument())
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    // Re-read to verify the original record still exists; use its current output list.
                    var current = WallStore.Read(doc.Database, tr, id);
                    wall.Outputs = current.Outputs;
                    WallBuilder.Regenerate(doc.Database, tr, wall); tr.Commit();
                }
                doc.Editor.WriteMessage("\nRegenerated wall {0} with {1} solids.", wall.Id, wall.Outputs.Count);
            });
        }

        [CommandMethod("RWALLINFO", CommandFlags.Modal)]
        public void Info()
        {
            Run(doc =>
            {
                var id = SelectWall(doc);
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var w = WallStore.Read(doc.Database, tr, id); double s = w.UnitsPerDisplayUnit;
                    doc.Editor.WriteMessage("\nWall {0}\nBaseline handle: {1}; base surface: {2}; top surface: {3}" +
                        "\nWall width: {4:G6}; footing width/depth: {5:G6}/{6:G6}; height: {7:G6}" +
                        "\nBase/top offsets: {8:G6}/{9:G6}; sample interval: {10:G6} {11}; output solids: {12}",
                        id, w.Baseline, w.BaseSurface ?? "baseline", w.TopSurface ?? "height", w.WallWidth / s,
                        w.FootingWidth / s, w.FootingDepth / s, w.Height / s, w.BaseOffset / s, w.TopOffset / s,
                        w.SampleInterval / s, w.DisplayUnit, w.Outputs.Count);
                }
            });
        }

        [CommandMethod("RWALLRIBBON", CommandFlags.Modal)]
        public void Ribbon() { Run(doc => { if (!Plugin.AddRibbon()) doc.Editor.WriteMessage("\nOpen the AutoCAD ribbon, then run RWALLRIBBON again."); }); }

        private static string SelectWall(Document doc)
        {
            var p = new PromptEntityOptions("\nSelect a generated wall or foundation solid: ");
            p.SetRejectMessage("\nSelect a 3D solid."); p.AddAllowedClass(typeof(Solid3d), true);
            var r = doc.Editor.GetEntity(p); Require(r.Status);
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var entity = (Entity)tr.GetObject(r.ObjectId, OpenMode.ForRead);
                string id = WallStore.GetTag(entity);
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("That solid is not a generated retaining wall output.");
                var wall = WallStore.Read(doc.Database, tr, id);
                if (!wall.Outputs.Contains(entity.Handle.ToString())) throw new InvalidOperationException("The selected solid is not an output in the wall record (it may be a copy).");
                return id;
            }
        }

        private static void Configure(Editor ed, WallData w)
        {
            double s = w.UnitsPerDisplayUnit;
            ed.WriteMessage("\nAll dimensions and offsets are in {0}. Press Enter to accept defaults; Esc cancels.", w.DisplayUnit);
            w.WallWidth = AskDouble(ed, "Wall thickness", w.WallWidth / s, false) * s;
            w.FootingWidth = AskDouble(ed, "Centered foundation width", w.FootingWidth / s, false) * s;
            w.FootingDepth = AskDouble(ed, "Foundation depth below wall base", w.FootingDepth / s, false) * s;
            w.Height = AskDouble(ed, "Wall height when no top target is used", w.Height / s, false) * s;
            w.BaseOffset = AskDouble(ed, "Base elevation offset", w.BaseOffset / s, true) * s;
            w.TopOffset = AskDouble(ed, "Top surface elevation offset", w.TopOffset / s, true) * s;
            w.SampleInterval = AskDouble(ed, "Maximum sampling interval along baseline", w.SampleInterval / s, false) * s;
            w.BaseSurface = AskSurface(ed, "base", w.BaseSurface);
            w.TopSurface = AskSurface(ed, "top", w.TopSurface);
            Validation.Check(w);
        }
        private static double AskDouble(Editor ed, string label, double current, bool signed)
        {
            var p = new PromptDoubleOptions("\n" + label + " <" + current.ToString("G6", CultureInfo.CurrentCulture) + ">: ")
            { AllowNone = true, AllowNegative = signed, AllowZero = signed, DefaultValue = current, UseDefaultValue = true };
            var r = ed.GetDouble(p); if (r.Status == PromptStatus.None) return current; Require(r.Status); return r.Value;
        }
        private static string AskSurface(Editor ed, string label, string existing)
        {
            if (!CivilSurfaceResolver.Available)
            {
                if (!string.IsNullOrEmpty(existing))
                    ed.WriteMessage("\nCivil 3D is not loaded; the saved {0} surface target will be ignored.", label);
                return null;
            }
            var p = new PromptKeywordOptions("\n" + label + " target [Keep/Select/None] <Keep>: ");
            p.Keywords.Add("Keep"); p.Keywords.Add("Select"); p.Keywords.Add("None"); p.Keywords.Default = "Keep"; p.AllowNone = true;
            var r = ed.GetKeywords(p); if (r.Status == PromptStatus.None) return existing; Require(r.Status);
            if (r.StringResult == "None") return null;
            if (r.StringResult != "Select") return existing;
            var select = new PromptEntityOptions("\nSelect Civil 3D " + label + " surface: ");
            select.SetRejectMessage("\nSelect a Civil 3D surface."); select.AddAllowedClass(CivilSurfaceResolver.SurfaceType, false);
            var picked = ed.GetEntity(select); Require(picked.Status);
            return picked.ObjectId.Handle.ToString();
        }
        private static Tuple<string, double> GetUnits(Editor ed)
        {
            int units = Convert.ToInt32(AcApp.GetSystemVariable("INSUNITS"), CultureInfo.InvariantCulture);
            switch (units)
            {
                case 1: return Tuple.Create("ft", 12.0); // inches
                case 2: return Tuple.Create("ft", 1.0);
                case 4: return Tuple.Create("m", 1000.0);
                case 5: return Tuple.Create("m", 100.0);
                case 6: return Tuple.Create("m", 1.0);
                default:
                    var p = new PromptKeywordOptions("\nDrawing INSUNITS is unitless or unsupported. Choose drawing units [Meters/Feet/Inches/Millimeters/Centimeters]: ");
                    foreach (string x in new[] { "Meters", "Feet", "Inches", "Millimeters", "Centimeters" }) p.Keywords.Add(x);
                    var r = ed.GetKeywords(p); Require(r.Status);
                    switch (r.StringResult)
                    {
                        case "Meters": return Tuple.Create("m", 1.0);
                        case "Feet": return Tuple.Create("ft", 1.0);
                        case "Inches": return Tuple.Create("ft", 12.0);
                        case "Millimeters": return Tuple.Create("m", 1000.0);
                        case "Centimeters": return Tuple.Create("m", 100.0);
                        default: throw new OperationCanceledException();
                    }
            }
        }
        private static void Require(PromptStatus status)
        {
            if (status == PromptStatus.Cancel || status == PromptStatus.None) throw new OperationCanceledException();
            if (status != PromptStatus.OK) throw new InvalidOperationException("Input could not be read (" + status + ").");
        }
        private static void Run(Action<Document> action)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { action(doc); }
            catch (OperationCanceledException) { doc.Editor.WriteMessage("\nRetaining wall command cancelled; drawing unchanged."); }
            catch (System.Exception ex) { doc.Editor.WriteMessage("\nRetaining wall error: {0}", ex.Message); }
        }
    }
}
