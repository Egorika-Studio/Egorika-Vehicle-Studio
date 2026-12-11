using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CodeWalker.GameFiles;
using DX = SharpDX;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        Vehicle collisionOwner;
        string collisionBone, collisionLevel;
        readonly List<GeometryModel3D> collisionModels = new List<GeometryModel3D>();
        readonly Dictionary<string, List<GeometryModel3D>> collisionCache = new Dictionary<string, List<GeometryModel3D>>();

        void ShowCollisionBone(string bone)
        {
            string level = levels.SelectedItem as string;
            if (vehicle == collisionOwner && bone == collisionBone && level == collisionLevel) return;
            if (vehicle != collisionOwner)
            {
                foreach (var model in collisionCache.Values.SelectMany(models => models)) outlineMeshes.Remove((MeshGeometry3D)model.Geometry);
                collisionCache.Clear();
            }
            collisionOwner = vehicle; collisionBone = bone; collisionLevel = level;
            collisionModels.Clear();
            if (vehicle != null && !String.IsNullOrWhiteSpace(bone))
            {
                try
                {
                    string key = (level ?? "") + ":" + bone;
                    List<GeometryModel3D> models;
                    if (!collisionCache.TryGetValue(key, out models)) collisionCache[key] = models = vehicle.CollisionModels(bone, level);
                    collisionModels.AddRange(models);
                }
                catch (Exception ex) { status.Text = Ui.Text("Коллизия: ", "Collision: ") + ex.Message; }
            }
            RefreshScene();
            if (!String.IsNullOrWhiteSpace(bone) && collisionModels.Count == 0)
                status.Text = bone + Ui.Text(" · В модели нет поддерживаемой коллизии этой кости.", " · No supported collision geometry for this bone in the model.");
        }
    }

    sealed partial class Vehicle
    {
        // Use the fragment's collision data, not the visible drawable or its bounding box.
        internal List<GeometryModel3D> CollisionModels(string boneName, string level)
        {
            var result = new List<GeometryModel3D>();
            var fragment = level != null && level.StartsWith("_hi.yft", StringComparison.Ordinal) && highFragment != null ? highFragment : baseFragment;
            if (fragment != null && (fragment.PhysicsLODGroup == null || fragment.PhysicsLODGroup.PhysicsLOD1 == null || fragment.PhysicsLODGroup.PhysicsLOD1.Bound == null)) fragment = baseFragment;
            var skeleton = fragment == null || fragment.Drawable == null ? null : fragment.Drawable.Skeleton;
            var bone = skeleton == null || skeleton.Bones == null ? null : skeleton.Bones.Items.FirstOrDefault(b => String.Equals(b.Name, boneName, StringComparison.OrdinalIgnoreCase));
            var physics = fragment == null || fragment.PhysicsLODGroup == null ? null : fragment.PhysicsLODGroup.PhysicsLOD1;
            var composite = physics == null ? null : physics.Bound as BoundComposite;
            var bounds = composite == null || composite.Children == null ? null : composite.Children.data_items;
            if (bone == null || bounds == null || physics.Children == null) return result;
            foreach (var child in physics.Children.data_items.Where(child => child != null && child.BoneTag == bone.Tag))
            {
                int index = child.OwnerFragPhysIndex;
                if (index >= 0 && index < bounds.Length)
                    AddCollisionModel(bounds[index], composite.Transform, result);
            }
            return result;
        }

        static void AddCollisionModel(Bounds bound, DX.Matrix parent, List<GeometryModel3D> result)
        {
            if (bound == null) return;
            var transform = bound.Transform * parent;
            var composite = bound as BoundComposite;
            if (composite != null)
            {
                if (composite.Children != null) foreach (var child in composite.Children.data_items) AddCollisionModel(child, transform, result);
                return;
            }
            var mesh = new MeshGeometry3D();
            Action<DX.Vector3, DX.Vector3, DX.Vector3> triangle = (a, b, c) =>
            {
                int start = mesh.Positions.Count;
                foreach (var point in new[] { a, b, c }) mesh.Positions.Add(Point(DX.Vector3.TransformCoordinate(point, transform)));
                mesh.TriangleIndices.Add(start); mesh.TriangleIndices.Add(start + 1); mesh.TriangleIndices.Add(start + 2);
            };
            var geometry = bound as BoundGeometry;
            if (geometry != null && geometry.Vertices != null && geometry.Polygons != null)
            {
                foreach (var polygon in geometry.Polygons.OfType<BoundPolygonTriangle>())
                {
                    var indices = new[] { polygon.vertIndex1, polygon.vertIndex2, polygon.vertIndex3 };
                    if (indices.Any(index => index < 0 || index >= geometry.Vertices.Length)) continue;
                    triangle(geometry.Vertices[indices[0]] + geometry.CenterGeom,
                        geometry.Vertices[indices[1]] + geometry.CenterGeom, geometry.Vertices[indices[2]] + geometry.CenterGeom);
                }
            }
            else if (bound is BoundBox)
            {
                var min = bound.BoxMin; var max = bound.BoxMax;
                var p = Enumerable.Range(0, 8).Select(i => new DX.Vector3((i & 1) == 0 ? min.X : max.X,
                    (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z)).ToArray();
                int[] faces = { 0,2,3,0,3,1, 4,5,7,4,7,6, 0,1,5,0,5,4, 2,6,7,2,7,3, 0,4,6,0,6,2, 1,3,7,1,7,5 };
                for (int i = 0; i < faces.Length; i += 3) triangle(p[faces[i]], p[faces[i + 1]], p[faces[i + 2]]);
            }
            else if (bound is BoundSphere)
            {
                Func<int, int, DX.Vector3> vertex = (u, v) =>
                {
                    double a = u * Math.PI * 2 / 24, b = v * Math.PI / 12;
                    return bound.SphereCenter + new DX.Vector3((float)(Math.Cos(a) * Math.Sin(b)), (float)(Math.Sin(a) * Math.Sin(b)), (float)Math.Cos(b)) * bound.SphereRadius;
                };
                for (int u = 0; u < 24; u++) for (int v = 0; v < 12; v++)
                { triangle(vertex(u,v), vertex(u+1,v+1), vertex(u+1,v)); triangle(vertex(u,v), vertex(u,v+1), vertex(u+1,v+1)); }
            }
            else if (bound is BoundDisc || bound is BoundCylinder || bound is BoundCapsule)
            {
                bool disc = bound is BoundDisc, capsule = bound is BoundCapsule;
                var center = (bound.BoxMin + bound.BoxMax) * 0.5f;
                var half = (bound.BoxMax - bound.BoxMin) * 0.5f;
                float radius = disc ? Math.Max(half.Y, half.Z) : Math.Max(half.X, half.Z);
                float length = disc ? half.X : half.Y;
                float straight = capsule ? Math.Max(0, length - radius) : length;
                int rings = capsule ? 14 : 1;
                Func<int, int, DX.Vector3> vertex = (u, v) =>
                {
                    double angle = u * Math.PI * 2 / 24;
                    double latitude = capsule ? v * Math.PI / rings : 0;
                    float r = capsule ? radius * (float)Math.Sin(latitude) : radius;
                    float axial = capsule ? radius * (float)Math.Cos(latitude) + (v <= rings / 2 ? straight : -straight) : (v == 0 ? length : -length);
                    return center + (disc ? new DX.Vector3(axial, r * (float)Math.Cos(angle), r * (float)Math.Sin(angle)) :
                        new DX.Vector3(r * (float)Math.Cos(angle), axial, r * (float)Math.Sin(angle)));
                };
                for (int u = 0; u < 24; u++) for (int v = 0; v < rings; v++)
                { triangle(vertex(u,v), vertex(u+1,v+1), vertex(u+1,v)); triangle(vertex(u,v), vertex(u,v+1), vertex(u+1,v+1)); }
                if (!capsule) for (int u = 0; u < 24; u++)
                {
                    var axis = disc ? new DX.Vector3(length,0,0) : new DX.Vector3(0,length,0);
                    triangle(center + axis, vertex(u+1,0), vertex(u,0));
                    triangle(center - axis, vertex(u,1), vertex(u+1,1));
                }
            }
            // Unsupported primitive types are intentionally not replaced with the visible mesh.
            if (mesh.TriangleIndices.Count == 0) return;
            mesh.Freeze();
            var model = new GeometryModel3D(mesh, null); model.Freeze(); result.Add(model);
        }
    }
}
