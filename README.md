# Civil Retaining Wall — Civil 3D 2024 plugin

A parametric retaining-wall generator for Autodesk Civil 3D 2024 (.NET Framework 4.8).
Select an open baseline polyline, configure wall and footing dimensions, optionally
target Civil 3D surfaces for the wall base and top, and generate 3D wall + foundation
solids. Parameters are stored in the DWG so the wall can be edited and regenerated
without duplicating geometry.

## Target / compatibility

- Civil 3D 2024 (AutoCAD 2024 platform), x64, .NET Framework 4.8, C# 7.3.
- References are resolved from the Civil 3D install directory (`Civil3DDir` MSBuild
  property, default `C:\Program Files\Autodesk\AutoCAD 2024`). Autodesk assemblies are
  **not** copied to output (`Private=false`) — they are provided by Civil 3D at runtime.
- The plugin must be rebuilt against the exact Civil 3D version in use. Do not load a
  DLL built for another major version.

## Build (Windows, Visual Studio / MSBuild)

```powershell
msbuild src\RetainingWall\RetainingWall.csproj /p:Configuration=Release /p:Platform=x64
# or, if Civil 3D is installed elsewhere:
msbuild src\RetainingWall\RetainingWall.csproj /p:Configuration=Release /p:Platform=x64 /p:Civil3DDir="D:\Autodesk\AutoCAD 2024"
```

Output: `src\RetainingWall\bin\x64\Release\CivilRetainingWall.dll`

In Civil 3D, run `NETLOAD`, select the DLL, then run `RWALLRIBBON` (the plugin also
adds the **Retaining Wall** ribbon tab automatically on startup).

## Workflow

1. Draw an open 2D (`Polyline`) or 3D (`Polyline3d`) baseline. Closed baselines and
   sharp reversals (>120°) are rejected.
2. Run `RWALLCREATE` and pick the baseline.
3. Enter dimensions. Prompts are shown in the drawing's display unit:
   - Drawing `INSUNITS` is read automatically (inches/feet → feet; mm/cm/m → metres).
     Unitless/unsupported drawings prompt once for Meters/Feet/Inches/Millimeters/Centimeters.
   - Wall thickness, centered footing width, footing depth below the wall base,
     fallback wall height, base/top elevation offsets, and maximum sampling interval.
   - Base target: **Keep** (use baseline Z), **Select** a Civil 3D surface, or **None**.
   - Top target: **Keep** (base + height), **Select** a Civil 3D surface, or **None**.
4. The plugin samples the baseline (every vertex plus regular intervals, max 1,000
   segments), builds rectangular station profiles, and lofts wall solids
   (`RW-WALL` layer) and foundation solids (`RW-FOUNDATION` layer) in one transaction.
5. `RWALLEDIT` — pick any generated solid, change parameters, regenerate. Old solids
   are erased in the same transaction, so no duplicates remain.
6. `RWALLINFO` — pick a solid to print the stored parameters.

## How it works

- **Parameters** are serialized as JSON into an `Xrecord` in the named-objects
  dictionary `CIVIL_RETAINING_WALLS`, keyed by a GUID wall ID. Object handles (not
  ObjectIds) are stored so references survive DWG close/reopen.
- **Outputs** are tagged with XData application `CIVIL_RETAINING_WALL` containing the
  wall ID. Regeneration verifies every surviving output still belongs to the wall
  before erasing anything; any failure rolls back the whole transaction.
- **Sources are never modified**: the baseline and target surfaces are opened
  read-only. All writes happen under `Document.LockDocument()` inside a single
  `Transaction`.
- **Geometry**: at each station the wall is centered on the baseline with the given
  thickness; the footing is centered and extends below the wall base. Adjacent
  profiles are lofted with ruled, no-twist `LoftOptions` using `Region` cross-sections.

## Commands

| Command | Purpose |
|---|---|
| `RWALLCREATE` | Create a wall from a baseline polyline. |
| `RWALLEDIT` | Edit parameters of an existing wall and regenerate. |
| `RWALLINFO` | Show stored parameters for a wall. |
| `RWALLRIBBON` | (Re)add the Retaining Wall ribbon tab. |

## Limitations

- Baselines must be open polylines; splines, lines, and Civil alignments are not
  accepted as baselines (convert them to a polyline first).
- The wall is a smooth lofted solid (stone/concrete appearance is a material/style
  concern, not modelled as individual blocks).
- Sampling is capped at 1,000 segments per wall; increase the sampling interval for
  very long baselines.
- Target surfaces must cover the whole baseline in plan; sampling outside the
  surface reports an error and leaves the drawing unchanged.

## Project layout

```
src/RetainingWall/
  RetainingWall.csproj   Civil 3D 2024 / net48 project
  Plugin.cs              IExtensionApplication + ribbon tab
  Commands.cs            RWALLCREATE / RWALLEDIT / RWALLINFO / RWALLRIBBON
  WallBuilder.cs         Sampling, profiles, loft generation, regeneration
  WallStore.cs           Xrecord parameter store + XData tagging
  WallData.cs            Parameter record + validation
```
