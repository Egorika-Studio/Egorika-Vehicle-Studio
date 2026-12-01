using System;
using System.Collections.Generic;
using CodeWalker.GameFiles;
using CodeWalker.Utils;

namespace SentinelViewer
{
    sealed partial class Vehicle
    {
        bool wheelMaterialMaps;
        readonly Dictionary<ShaderFX, WheelSurface> wheelSurfaces = new Dictionary<ShaderFX, WheelSurface>();
        readonly Dictionary<Texture, WheelImage> wheelMapImages = new Dictionary<Texture, WheelImage>();
        WheelSurface WheelSurfaceFor(ShaderFX shader)
        {
            if (!wheelMaterialMaps || shader == null) return null;
            WheelSurface surface; if (wheelSurfaces.TryGetValue(shader, out surface)) return surface;
            var normal = ShaderParameter(shader, "bumpsampler") as TextureBase; var spec = ShaderParameter(shader, "specsampler") as TextureBase;
            object reflection = ShaderParameter(shader, "reflectivepower");
            double reflectivity = reflection is SharpDX.Vector4 ? ((SharpDX.Vector4)reflection).X : 0.45;
            surface = new WheelSurface { Normal = WheelMap(normal), Specular = WheelMap(spec), NormalName = normal == null ? null : normal.Name, SpecularName = spec == null ? null : spec.Name,
                Reflectivity = Double.IsNaN(reflectivity) || Double.IsInfinity(reflectivity) ? 0.45 : Math.Max(0, Math.Min(2, reflectivity)) };
            wheelSurfaces[shader] = surface; return surface;
        }
        WheelImage WheelMap(TextureBase reference)
        {
            if (reference == null) return null;
            var texture = reference as Texture;
            if (texture == null) textures.TryGetValue(reference.NameHash, out texture);
            if (texture == null && sourceTextures != null) texture = sourceTextures.Find(reference.Name, reference.NameHash);
            if (texture == null && gameTextures != null) texture = gameTextures.Find(reference.Name, reference.NameHash);
            if (texture == null) texture = SharedVehicleTextures.Find(reference.Name, reference.NameHash);
            if (texture == null) { MissingTextures.Add(reference.Name); return null; }
            WheelImage image;
            if (!wheelMapImages.TryGetValue(texture, out image))
            {
                try { image = new WheelImage(Convert.ToInt32(textureWidth.GetValue(texture, null)), Convert.ToInt32(textureHeight.GetValue(texture, null)), DDSIO.GetPixels(texture, 0)); }
                catch (Exception ex) { TextureErrors.Add(reference.Name + ": " + ex.Message); }
                wheelMapImages[texture] = image;
            }
            return image;
        }
    }
}
