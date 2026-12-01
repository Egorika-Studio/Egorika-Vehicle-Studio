using System;
using System.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
namespace SentinelViewer
{
    sealed partial class Vehicle
    {
        static bool TemplateProgram(ShaderFX shader,string name){return shader!=null&&(shader.Name.Hash==JenkHash.GenHash(name)||shader.FileName.Hash==JenkHash.GenHash(name+".sps"));}
        static bool TemplateTexture(TextureBase texture){string name=texture==null?"":texture.Name??"";return new[]{"blank","livery","_sign_","_sign","template"}.Any(token=>name.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0);}
        internal static int LiveryTemplateChannel(ShaderFX shader)
        {
            bool layered=new[]{"vehicle_paint3","vehicle_paint3_enveff","vehicle_paint3_lvr","vehicle_paint4","vehicle_paint4_emissive","vehicle_paint4_enveff","vehicle_paint5_enveff","vehicle_paint6","vehicle_paint7","vehicle_paint7_enveff","vehicle_paint8","vehicle_paint9"}.Any(name=>TemplateProgram(shader,name));
            if(layered&&new[]{"diffusesampler2","diffuse2sampler","diffusesampler3"}.Any(slot=>ShaderParameter(shader,slot) is TextureBase))return 1;
            if(TemplateTexture(DiffuseTexture(shader)))return 0;
            return -1;
        }
        internal static string LiveryTemplateReason(ShaderFX shader)
        {
            int channel=LiveryTemplateChannel(shader);return channel==1?"DiffuseSampler2 · UV2":channel==0?"DiffuseSampler · UV1 (blank / livery)":"";
        }
    }
}
