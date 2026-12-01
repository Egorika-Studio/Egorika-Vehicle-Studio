using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Media3D;
using CodeWalker.GameFiles;
using DX = SharpDX;

namespace SentinelViewer
{
    enum TyrePreviewState { Inflated, Punctured, OnRim }

    sealed class TyreDeformation
    {
        internal readonly DX.Vector4 Parameters, Parameters2;
        internal readonly DX.Matrix WheelWorld;
        static readonly uint Tire = JenkHash.GenHash("vehicle_tire"), TireFile = JenkHash.GenHash("vehicle_tire.sps"),
            Emissive = JenkHash.GenHash("vehicle_tire_emissive"), EmissiveFile = JenkHash.GenHash("vehicle_tire_emissive.sps");

        internal TyreDeformation(DX.Matrix wheelWorld, DX.Vector4 parameters, DX.Vector4 parameters2)
        {
            WheelWorld = wheelWorld; Parameters = parameters; Parameters2 = parameters2;
        }

        internal static TyreDeformation Stationary(TyrePreviewState state, double? rimRadius, DX.Matrix wheelWorld)
        {
            if (state == TyrePreviewState.Inflated) return null;
            if (!rimRadius.HasValue || Double.IsNaN(rimRadius.Value) || Double.IsInfinity(rimRadius.Value) || rimRadius <= 0 || rimRadius > 10)
                throw new ArgumentOutOfRangeException("rimRadius", Ui.Text("rimRadius должен быть положительным числом до 10.", "rimRadius must be a positive number up to 10."));
            float radius = (float)rimRadius.Value;
            var origin = DX.Vector3.TransformCoordinate(DX.Vector3.Zero, wheelWorld);
            var inverse = DX.Matrix.Invert(wheelWorld);
            var up = DX.Vector3.TransformNormal(DX.Vector3.UnitZ, inverse);
            float scale = (float)Math.Sqrt(wheelWorld.M23 * wheelWorld.M23 + wheelWorld.M33 * wheelWorld.M33);
            if (scale < 0.00001f) throw new ArgumentException("Invalid wheel transform.");
            // Static, level-ground inputs. The game's runtime contact/suspension solver is
            // not recreated here; lateral side-load and rolling bulge are deliberately zero.
            return new TyreDeformation(wheelWorld, new DX.Vector4(0, up.Y, up.Z, 0),
                new DX.Vector4(radius, origin.Z - radius * scale, 1.0f / 0.03f, state == TyrePreviewState.OnRim ? 0 : 1));
        }

        internal static bool Supports(ShaderFX shader)
        {
            if (shader == null) return false;
            return shader.Name.Hash == Tire || shader.FileName.Hash == TireFile || shader.Name.Hash == Emissive || shader.FileName.Hash == EmissiveFile;
        }

        internal DX.Vector3 Apply(DX.Vector3 point)
        {
            // Equivalent positional branch from the installed Legacy vehicle_tire vertex
            // shader. Work in wheel-local coordinates, before the wheel world transform.
            float radialSquared = point.Y * point.Y + point.Z * point.Z;
            float rim = Parameters2.X;
            if (radialSquared <= rim * rim) return point;
            var scaled = point * Parameters2.W;
            float shoulder = rim * 1.1f;
            if (!(shoulder * shoulder < radialSquared * Parameters2.W)) return scaled;
            float worldZ = DX.Vector3.TransformCoordinate(point, WheelWorld).Z;
            float contact = Parameters2.Y;
            if (!(worldZ < contact + 0.03f)) return scaled;
            float blend = Math.Min((contact + 0.03f - worldZ) * Parameters2.Z, 1);
            float penetration = Math.Max(contact - worldZ, 0);
            return new DX.Vector3(scaled.X + (point.X * Parameters.X - Parameters.W) * blend,
                scaled.Y + Parameters.Y * penetration, scaled.Z + Parameters.Z * penetration);
        }
    }

    sealed partial class Viewer
    {
        static void CheckTyreDeformation(Vehicle model, string asset, string[] dictionaries, List<string> lines)
        {
            var original = model.WheelThumbnailPieces(asset, dictionaries);
            var originalPoints = original.SelectMany(piece => ((MeshGeometry3D)piece.Model.Geometry).Positions).ToArray();
            int triangles = original.Sum(piece => ((MeshGeometry3D)piece.Model.Geometry).TriangleIndices.Count);
            foreach (var state in new[] { TyrePreviewState.Punctured, TyrePreviewState.OnRim })
            {
                var deformed = model.WheelThumbnailPieces(asset, dictionaries, 0.398, state);
                var points = deformed.SelectMany(piece => ((MeshGeometry3D)piece.Model.Geometry).Positions).ToArray();
                if (points.Length != originalPoints.Length || deformed.Sum(piece => ((MeshGeometry3D)piece.Model.Geometry).TriangleIndices.Count) != triangles || !points.Where((point, index) => (point - originalPoints[index]).Length > 0.00001).Any()) throw new InvalidDataException("Tyre preview must deform vertices while preserving the full mesh topology.");
                var previous = model.WheelThumbnailPieces(asset, dictionaries, 0.28, state).SelectMany(piece => ((MeshGeometry3D)piece.Model.Geometry).Positions).ToArray();
                if (!points.Where((point, index) => (point - previous[index]).Length > 0.00001).Any()) throw new InvalidDataException("Changing rimRadius did not change the tyre deformation.");
                if (state == TyrePreviewState.Punctured && !points.Where((point, index) => originalPoints[index].Z < -0.438 && point.Z > originalPoints[index].Z + 0.01).Any()) throw new InvalidDataException("Punctured tyre did not flatten at ground contact.");
                var fits = model.BuildWheelPreview(asset, dictionaries, 0, 0.398, state);
                foreach (var level in fits.Values)
                    foreach (var group in level.GroupBy(piece => piece.Bone))
                    {
                        var values = group.SelectMany(piece => ((MeshGeometry3D)piece.Model.Geometry).Positions).ToArray();
                        if (values.Any(point => Double.IsNaN(point.Z) || Double.IsInfinity(point.Z))) throw new InvalidDataException("Tyre preview produced non-finite wheel vertices.");
                    }
                SaveWheelThumbnail(Path.Combine(StudioPaths.Root, "wheel-" + state + ".png"), DrawWheelThumbnail(deformed));
            }
            foreach (var state in new[] { TyrePreviewState.Punctured, TyrePreviewState.OnRim })
            {
                var deform = TyreDeformation.Stationary(state, 0.398, DX.Matrix.Identity);
                var point = new DX.Vector3(0.1f, 0.2f, 0.1f);
                if (deform.Apply(point) != point) throw new InvalidDataException("Tyre deformation moved the protected rim interior.");
                if (state == TyrePreviewState.OnRim && deform.Apply(new DX.Vector3(0.1f, 0.5f, 0)) != DX.Vector3.Zero) throw new InvalidDataException("On-rim mode did not collapse outer tyre vertices like the shader branch.");
                var right = TyreDeformation.Stationary(state, 0.398, DX.Matrix.RotationY((float)Math.PI));
                if (state == TyrePreviewState.Punctured && right.Apply(new DX.Vector3(0.1f, 0, 0.5f)).Z >= 0.5f) throw new InvalidDataException("The mirrored right wheel deformed toward the wrong ground direction.");
            }
            if (!original.SelectMany(piece => ((MeshGeometry3D)piece.Model.Geometry).Positions).SequenceEqual(originalPoints)) throw new InvalidDataException("Tyre preview modified the original wheel geometry.");
            bool invalid = false; try { TyreDeformation.Stationary(TyrePreviewState.Punctured, Double.NaN, DX.Matrix.Identity); } catch (ArgumentOutOfRangeException) { invalid = true; }
            if (!invalid) throw new InvalidDataException("Tyre preview accepted a non-finite rim radius.");
            SaveWheelThumbnail(Path.Combine(StudioPaths.Root, "wheel-intact.png"), DrawWheelThumbnail(original));
            var before = new Viewer(); var after = new Viewer();
            try
            {
                before.vehicle = after.vehicle = model;
                var row = new WheelRow { CategoryIndex = 0, WheelName = Path.GetFileNameWithoutExtension(asset), RimRadius = "0.398", Order = 7, SourceName = asset, Imported = true, OriginKey = "tyre-regression" };
                before.wheelEdits.Add(row); before.wheelFits[1] = new WheelFit { Row = row, Axle = 1, Name = row.WheelName, PreviewRimRadius = 0.398, TyreState = TyrePreviewState.Punctured, Asset = new WheelAsset { File = asset, Textures = dictionaries }, Meshes = model.BuildWheelPreview(asset, dictionaries, 1, 0.398, TyrePreviewState.Punctured) };
                var settings = before.CaptureWheelSettings();
                CompleteProjectCheck(() => after.RestoreWheelSettings(new System.Xml.Linq.XElement("project", settings), null, new string[0], new string[0], new Dictionary<string, string>()));
                if (after.wheelFits[1].TyreState != TyrePreviewState.Punctured || after.wheelFits[1].PreviewRimRadius != 0.398 || after.wheelFits[1].Row.Order != 7) throw new InvalidDataException("Project round-trip lost the tyre state, preview radius or wheel order.");
                after.ResetWheelSettings();
                var legacy = new System.Xml.Linq.XElement(settings); var fit = legacy.Element("fit"); fit.Attribute("tyreState").Remove(); fit.Attribute("previewRimRadius").Remove(); fit.SetAttributeValue("rimCutaway", "0.398");
                CompleteProjectCheck(() => after.RestoreWheelSettings(new System.Xml.Linq.XElement("project", legacy), null, new string[0], new string[0], new Dictionary<string, string>()));
                if (after.wheelFits[1].TyreState != TyrePreviewState.OnRim) throw new InvalidDataException("Legacy cutaway settings were not migrated to the on-rim shader mode.");
            }
            finally { before.Close(); after.Close(); }
            lines.Add("Tyre deformation: real YDR, full topology retained, radius-sensitive punctured/on-rim modes, protected rim, ground contact, mirrored right wheel, finite vertices and unchanged source mesh passed.");
            lines.Add("Tyre project: state, radius, wheel order and old cutaway-to-on-rim migration passed.");
        }
    }
}
