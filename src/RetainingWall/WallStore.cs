using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;
using Autodesk.AutoCAD.DatabaseServices;

namespace CivilRetainingWall
{
    internal static class WallStore
    {
        internal const string DictionaryName = "CIVIL_RETAINING_WALLS";
        internal const string AppName = "CIVIL_RETAINING_WALL";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 4000000 };

        internal static ObjectId Resolve(Database db, string handle)
        {
            long value;
            if (string.IsNullOrEmpty(handle) || !long.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) return ObjectId.Null;
            try { return db.GetObjectId(false, new Handle(value), 0); }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return ObjectId.Null; }
        }

        private static DBDictionary Dictionary(Database db, Transaction tr, bool create)
        {
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (nod.Contains(DictionaryName)) return (DBDictionary)tr.GetObject(nod.GetAt(DictionaryName), create ? OpenMode.ForWrite : OpenMode.ForRead);
            if (!create) return null;
            nod.UpgradeOpen();
            var result = new DBDictionary();
            nod.SetAt(DictionaryName, result);
            tr.AddNewlyCreatedDBObject(result, true);
            return result;
        }

        internal static WallData Read(Database db, Transaction tr, string id)
        {
            var dict = Dictionary(db, tr, false);
            if (dict == null || !dict.Contains(id)) throw new InvalidOperationException("Wall record not found: " + id);
            var record = (Xrecord)tr.GetObject(dict.GetAt(id), OpenMode.ForRead);
            var text = new StringBuilder();
            using (var data = record.Data)
            {
                if (data == null) throw new InvalidOperationException("Empty wall record.");
                foreach (TypedValue part in data)
                {
                    if (part.TypeCode != (int)DxfCode.Text || !(part.Value is string)) throw new InvalidOperationException("Invalid wall record.");
                    text.Append((string)part.Value);
                }
            }
            var wall = Json.Deserialize<WallData>(text.ToString());
            Validation.Check(wall);
            if (!string.Equals(wall.Id, id, StringComparison.Ordinal)) throw new InvalidOperationException("Wall record ID mismatch.");
            return wall;
        }

        internal static void Write(Database db, Transaction tr, WallData wall)
        {
            Validation.Check(wall);
            var dict = Dictionary(db, tr, true);
            Xrecord rec;
            if (dict.Contains(wall.Id)) rec = (Xrecord)tr.GetObject(dict.GetAt(wall.Id), OpenMode.ForWrite);
            else
            {
                rec = new Xrecord();
                dict.SetAt(wall.Id, rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            string json = Json.Serialize(wall);
            var parts = new List<TypedValue>();
            // Handles and parameter names are ASCII; keep each DXF text item below 255 bytes.
            for (int i = 0; i < json.Length; i += 200)
                parts.Add(new TypedValue((int)DxfCode.Text, json.Substring(i, Math.Min(200, json.Length - i))));
            using (var data = new ResultBuffer(parts.ToArray())) rec.Data = data;
        }

        internal static void EnsureApp(Database db, Transaction tr)
        {
            var table = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (table.Has(AppName)) return;
            table.UpgradeOpen();
            var reg = new RegAppTableRecord { Name = AppName };
            table.Add(reg);
            tr.AddNewlyCreatedDBObject(reg, true);
        }

        internal static void Tag(Entity entity, string wallId)
        {
            using (var data = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppName),
                                              new TypedValue((int)DxfCode.ExtendedDataAsciiString, wallId)))
                entity.XData = data;
        }

        internal static string GetTag(Entity entity)
        {
            using (var data = entity.GetXDataForApplication(AppName))
            {
                if (data == null) return null;
                var values = data.AsArray();
                return values.Length == 2 && values[1].TypeCode == (int)DxfCode.ExtendedDataAsciiString ? values[1].Value as string : null;
            }
        }
    }
}
