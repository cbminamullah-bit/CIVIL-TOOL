using System;
using System.Reflection;

namespace CivilRetainingWall
{
    // Civil 3D surface support is resolved at runtime so the same DLL loads in
    // plain AutoCAD and in Civil 3D without a compile-time AeccDbMgd reference.
    internal static class CivilSurfaceResolver
    {
        private static bool _resolved;
        private static Type _surfaceType;

        internal static Type SurfaceType
        {
            get
            {
                if (!_resolved)
                {
                    _surfaceType =
                        Type.GetType("Autodesk.Civil.DatabaseServices.Surface, AeccDbMgd", false) ??
                        Type.GetType("Autodesk.Civil.DatabaseServices.Surface", false);
                    if (_surfaceType == null)
                    {
                        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            try
                            {
                                Type t = asm.GetType("Autodesk.Civil.DatabaseServices.Surface", false);
                                if (t != null) { _surfaceType = t; break; }
                            }
                            catch (System.Exception) { /* dynamic assemblies */ }
                        }
                    }
                    _resolved = true;
                }
                return _surfaceType;
            }
        }

        internal static bool Available { get { return SurfaceType != null; } }

        internal static bool IsSurface(object obj)
        {
            Type t = SurfaceType;
            return obj != null && t != null && t.IsInstanceOfType(obj);
        }

        internal static double FindElevationAtXY(object surface, double x, double y)
        {
            if (surface == null) throw new ArgumentNullException("surface");
            Type t = surface.GetType();
            MethodInfo m = t.GetMethod("FindElevationAtXY", new[] { typeof(double), typeof(double) });
            if (m == null)
                throw new InvalidOperationException("Surface type " + t.FullName + " does not provide FindElevationAtXY.");
            try
            {
                object result = m.Invoke(surface, new object[] { x, y });
                return Convert.ToDouble(result, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
        }
    }
}
