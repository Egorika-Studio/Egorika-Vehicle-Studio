using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Media3D;
using CodeWalker.GameFiles;
using DX = SharpDX;

namespace SentinelViewer
{
    sealed partial class Vehicle
    {
        internal string[] WheelMissingTextures = new string[0];
        internal List<Piece> WheelThumbnailPieces(string path, IEnumerable<string> dictionaries, double? rimRadius = null, TyrePreviewState tyreState = TyrePreviewState.Inflated)
        {
            DrawableBase drawable;
            if (Path.GetExtension(path).Equals(".ydr", StringComparison.OrdinalIgnoreCase))
            { var file = new YdrFile(); file.Load(File.ReadAllBytes(path)); drawable = file.Drawable; }
            else { var file = new YftFile(); file.Load(File.ReadAllBytes(path)); drawable = file.Fragment == null ? null : file.Fragment.Drawable; }
            if (drawable == null || drawable.DrawableModels == null) throw new InvalidDataException("The wheel model has no geometry.");
            var builder = new Vehicle(gameTextures);
            builder.wheelMaterialMaps = true;
            builder.wheelTyreDeformation = TyreDeformation.Stationary(tyreState, rimRadius, DX.Matrix.Identity);
            if (gameTextures != null) foreach (var dictionary in gameTextures.ForVehicle(Path.GetFileNameWithoutExtension(path))) builder.AddTextures(dictionary);
            var shaders = drawable.ShaderGroup == null || drawable.ShaderGroup.Shaders == null ? null : drawable.ShaderGroup.Shaders.data_items;
            var needed = (shaders ?? new ShaderFX[0]).Where(shader => shader != null).SelectMany(shader => new[] { DiffuseTexture(shader), ShaderParameter(shader, "bumpsampler") as TextureBase, ShaderParameter(shader, "specsampler") as TextureBase }).Where(texture => texture != null && !(texture is Texture)).Select(texture => texture.NameHash).Distinct().ToArray();
            var resolvedInPack = new HashSet<uint>();
            foreach (string dictionary in dictionaries.Reverse())
            {
                string stem = Path.GetFileNameWithoutExtension(dictionary), model = Path.GetFileNameWithoutExtension(path);
                bool specific = stem.Equals(model, StringComparison.OrdinalIgnoreCase) || stem.Equals(model + "+hi", StringComparison.OrdinalIgnoreCase) || stem.Equals("wheels_mods", StringComparison.OrdinalIgnoreCase) || stem.Equals("_egorika_wheel_textures", StringComparison.OrdinalIgnoreCase);
                if (!specific && needed.All(hash => builder.textures.ContainsKey(hash) || resolvedInPack.Contains(hash))) continue;
                var file = new YtdFile(); file.Load(File.ReadAllBytes(dictionary));
                if (file.TextureDict == null || file.TextureDict.Dict == null) continue;
                foreach (uint hash in needed.Where(hash => !resolvedInPack.Contains(hash)))
                { Texture texture; if (file.TextureDict.Dict.TryGetValue(hash, out texture)) { builder.textures[hash] = texture; resolvedInPack.Add(hash); } }
            }
            builder.AddTextures(drawable.ShaderGroup == null ? null : drawable.ShaderGroup.TextureDictionary);
            var lods = drawable.DrawableModels;
            int level = Array.FindIndex(new[] { lods.High, lods.Med, lods.Low, lods.VLow }, models => models != null && models.Length > 0);
            var result = new List<Piece>();
            if (level >= 0) builder.AddDrawable(drawable, level, new Bone[0], 0, DX.Matrix.Identity, result);
            WheelMissingTextures = builder.MissingTextures.Concat(builder.TextureErrors).ToArray();
            return result;
        }

        internal Dictionary<string, List<Piece>> BuildWheelPreview(string path, IEnumerable<string> dictionaries, int axle, double? rimRadius = null, TyrePreviewState tyreState = TyrePreviewState.Inflated)
        {
            DrawableBase drawable;
            if (Path.GetExtension(path).Equals(".ydr", StringComparison.OrdinalIgnoreCase))
            {
                var file = new YdrFile(); file.Load(File.ReadAllBytes(path)); drawable = file.Drawable;
            }
            else { var file = new YftFile(); file.Load(File.ReadAllBytes(path)); drawable = file.Fragment == null ? null : file.Fragment.Drawable; }
            if (drawable == null || drawable.DrawableModels == null) throw new InvalidDataException(Ui.Text("В модели колеса нет геометрии.", "The wheel model has no geometry."));
            var builder = new Vehicle(gameTextures) { };
            foreach (var pair in textures) builder.textures[pair.Key] = pair.Value;
            foreach (string dictionary in dictionaries)
            {
                var file = new YtdFile(); file.Load(File.ReadAllBytes(dictionary)); builder.AddTextures(file.TextureDict);
            }
            builder.AddTextures(drawable.ShaderGroup == null ? null : drawable.ShaderGroup.TextureDictionary);
            var bounds = drawable.BoundingBoxMax - drawable.BoundingBoxMin;
            var center = (drawable.BoundingBoxMax + drawable.BoundingBoxMin) * 0.5f;
            if (bounds.X < 0.0001f || bounds.Y < 0.0001f || bounds.Z < 0.0001f) throw new InvalidDataException(Ui.Text("Некорректные размеры колеса.", "Invalid wheel dimensions."));
            var tags = new HashSet<int>(Bones.Values.Where(bone => bone.Name.StartsWith("wheel_", StringComparison.OrdinalIgnoreCase) &&
                (axle == 0 || (axle == 1) == FrontWheel(bone.Name))).Select(bone => (int)bone.Tag));
            var result = new Dictionary<string, List<Piece>>();
            foreach (var level in Levels)
            {
                int preferred = level.Key == "_hi.yft" ? 0 : level.Key == "High" || level.Key.EndsWith(" / Medium") ? 1 :
                    level.Key == "Medium" || level.Key.EndsWith(" / Low") ? 2 : 3;
                var lods = new[] { drawable.DrawableModels.High, drawable.DrawableModels.Med, drawable.DrawableModels.Low, drawable.DrawableModels.VLow };
                int lod = preferred;
                while (lod > 0 && (lods[lod] == null || lods[lod].Length == 0)) lod--;
                if (lods[lod] == null || lods[lod].Length == 0) lod = Array.FindIndex(lods, models => models != null && models.Length > 0);
                var output = new List<Piece>();
                result[level.Key] = output;
                if (lod < 0) continue;
                foreach (var group in level.Value.Where(piece => tags.Contains(piece.Bone)).GroupBy(piece => piece.Bone))
                {
                    var target = Rect3D.Empty;
                    foreach (var piece in group) target.Union(piece.Model.Bounds);
                    if (target.IsEmpty || target.SizeX < 0.0001 || target.SizeY < 0.0001 || target.SizeZ < 0.0001) continue;
                    var bone = Bones[group.Key];
                    var scale = DX.Matrix.Scaling((float)target.SizeX / bounds.X, (float)target.SizeY / bounds.Y, (float)target.SizeZ / bounds.Z);
                    bool right = bone.Name.StartsWith("wheel_r", StringComparison.OrdinalIgnoreCase) && !bone.Name.Equals("wheel_r", StringComparison.OrdinalIgnoreCase);
                    var transform = DX.Matrix.Translation(-center) * scale * (right ? DX.Matrix.RotationY((float)Math.PI) : DX.Matrix.Identity) *
                        DX.Matrix.Translation((float)(target.X + target.SizeX / 2), (float)(target.Y + target.SizeY / 2), (float)(target.Z + target.SizeZ / 2));
                    builder.wheelTyreDeformation = TyreDeformation.Stationary(tyreState, rimRadius, transform);
                    builder.AddDrawable(drawable, lod, new Bone[0], group.Key, transform, output, correctScaledNormals: true);
                }
            }
            if (result.Values.All(pieces => pieces.Count == 0)) throw new InvalidDataException(Ui.Text("На выбранной оси не найдены отдельные колёса.", "No separate wheels were found on the selected axle."));
            return result;
        }

        internal static bool FrontWheel(string name)
        {
            return name.EndsWith("_lf", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_rf", StringComparison.OrdinalIgnoreCase) || name.Equals("wheel_f", StringComparison.OrdinalIgnoreCase);
        }
    }
}
