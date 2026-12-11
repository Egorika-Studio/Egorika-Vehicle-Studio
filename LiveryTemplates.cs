using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
namespace SentinelViewer
{
    sealed partial class Vehicle
    {
        internal static List<Piece> TuningTemplatePieces(YftFile file, string lod, int bone)
        {
            var result = new List<Piece>(); if (file == null || file.Fragment == null) return result;
            int level = lod == "_hi.yft" ? 0 : lod == "High" || lod == "_hi.yft / Medium" ? 1 : lod == "Medium" || lod == "_hi.yft / Low" ? 2 : 3;
            var drawables = new List<DrawableBase>(); if (file.Fragment.Drawable != null) drawables.Add(file.Fragment.Drawable);
            if (file.Fragment.DrawableArray != null) drawables.AddRange(file.Fragment.DrawableArray.data_items);
            foreach (var drawable in drawables)
            {
                if (drawable == null || drawable.DrawableModels == null) continue;
                var models = new[] { drawable.DrawableModels.High, drawable.DrawableModels.Med, drawable.DrawableModels.Low, drawable.DrawableModels.VLow }[level]; if (models == null) continue;
                foreach (var model in models) foreach (var geo in model.Geometries)
                {
                    int channel = LiveryTemplateChannel(geo.Shader); var data = geo.VertexData;
                    if (channel < 0 || data == null || data.Info == null || geo.IndexBuffer == null) continue;
                    PointCollection first = (data.Info.Flags & 64) != 0 ? new PointCollection(data.VertexCount) : null, second = (data.Info.Flags & 128) != 0 ? new PointCollection(data.VertexCount) : null;
                    for (int i = 0; i < data.VertexCount; i++) { if (first != null) { var uv = data.GetVector2(i, 6); first.Add(new Point(uv.X, uv.Y)); } if (second != null) { var uv = data.GetVector2(i, 7); second.Add(new Point(uv.X, uv.Y)); } }
                    if (first != null) first.Freeze(); if (second != null) second.Freeze();
                    var mesh = new MeshGeometry3D { TriangleIndices = new Int32Collection(geo.IndexBuffer.Indices.Select(index => (int)index)) }; mesh.Freeze();
                    var geometry = new GeometryModel3D { Geometry = mesh }; geometry.Freeze(); var diffuse = DiffuseTexture(geo.Shader);
                    result.Add(new Piece { Bone = bone, Uv1 = first, Uv2 = second, Model = geometry, TemplateUv = channel, TemplateReason = LiveryTemplateReason(geo.Shader), MaterialName = geo.ShaderID + " · " + (geo.Shader == null ? "material" : geo.Shader.Name.ToString()) + (diffuse == null ? "" : " · " + diffuse.Name) });
                }
            }
            return result;
        }
        static bool TemplateProgram(ShaderFX shader,string name){return shader!=null&&(shader.Name.Hash==JenkHash.GenHash(name)||shader.FileName.Hash==JenkHash.GenHash(name+".sps"));}
        internal static int LiveryTemplateChannel(ShaderFX shader)
        {
            // These are texture names, not shader names. A renamed diffuse on a paint
            // shader is still a paint/livery surface; glass, interiors and detail meshes are not.
            if (shader == null || !bodyPaintHashes.Contains(shader.Name.Hash) && !bodyPaintFileHashes.Contains(shader.FileName.Hash)) return -1;
            bool layered=new[]{"vehicle_paint3","vehicle_paint3_enveff","vehicle_paint3_lvr","vehicle_paint4","vehicle_paint4_emissive","vehicle_paint4_enveff","vehicle_paint5_enveff","vehicle_paint6","vehicle_paint6_enveff","vehicle_paint7","vehicle_paint7_enveff","vehicle_paint8","vehicle_paint9"}.Any(name=>TemplateProgram(shader,name));
            if(layered)return 1;
            return 0;
        }
        internal static string LiveryTemplateReason(ShaderFX shader)
        {
            int channel=LiveryTemplateChannel(shader);return channel==1?"Livery sampler · UV2":channel==0?"Paint diffuse · UV1":"";
        }
    }
}
