using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using DX=SharpDX;

namespace SentinelViewer
{
    sealed class GamePedPose
    {
        internal const string PedName="mp_m_freemode_01";
        internal const string FemalePed="mp_f_freemode_01";
        internal string Ped;
        internal double HandError;
        internal bool HandIk;
        internal Model3DGroup Model;
        internal GameSeatDefinition Definition;
        internal string[] Assets;
        internal double Height;
        internal int Vertices, Tracks;
        internal string Debug;
    }
    sealed partial class Vehicle
    {
        internal static PedFile ReadGamePedVariation(string file)
        {
            var variation=new PedFile();RpfFile.LoadResourceFile(variation,File.ReadAllBytes(file),2);
            if(variation.VariationInfo==null)throw new InvalidDataException("Ped variation metadata is missing.");return variation;
        }
        static IEnumerable<MCPVDrawblData> DefaultGamePedComponents(PedFile variation)
        {
            for(int component=0;component<12;component++)
            {
                var data=variation.VariationInfo.GetComponentData(component);
                // Plain freemode outfit: the empty undershirt avoids overlapping the T-shirt;
                // shoes 1 use a finished texture rather than the placeholder in shoes 0.
                int index=component==8?15:component==6?1:0;
                if(data!=null&&data.DrawblData3!=null&&data.DrawblData3.Length>index)yield return data.DrawblData3[index];
            }
        }
        internal static string[] GamePedAssetNames(string variationFile,string dictionary,string ped=GamePedPose.PedName)
        {
            return new[]{ped+".yft",ped+".ymt",dictionary+".ycd"}
                .Concat(DefaultGamePedComponents(ReadGamePedVariation(variationFile)).SelectMany(item=>new[]{item.GetDrawableName(0)+".ydd",item.GetTextureName(0)+".ytd"})).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        internal static GamePedPose ReadGamePedPose(string[] files,GameSeatDefinition definition,string ped=GamePedPose.PedName,GamePedFit fit=null)
        {
            Func<string,string> path=name=>files.First(file=>Path.GetFileName(file).Equals(name,StringComparison.OrdinalIgnoreCase));
            var yft=new YftFile();yft.Load(File.ReadAllBytes(path(ped+".yft")));
            var variations=ReadGamePedVariation(path(ped+".ymt"));
            var ycd=new YcdFile();RpfFile.LoadResourceFile(ycd,File.ReadAllBytes(path(definition.Dictionary+".ycd")),46);
            var skeleton=yft.Fragment==null||yft.Fragment.Drawable==null?null:yft.Fragment.Drawable.Skeleton;
            if(skeleton==null)throw new InvalidDataException("Ped skeleton is missing.");skeleton=skeleton.Clone();skeleton.AssignBoneParents();skeleton.BuildBonesMap();skeleton.ResetBoneTransforms();
            var clip=ycd.ClipMap.Values.Select(entry=>entry.Clip).FirstOrDefault(item=>GameTextures.SeatingHash(item.ShortName)==GameTextures.SeatingHash(definition.Clip));
            if(clip==null)throw new InvalidDataException(definition.Dictionary+" / "+definition.Clip);
            var driven=new HashSet<ushort>();int tracks=0;
            Action<Animation,float> animate=(animation,time)=>
            {
                if(animation==null||animation.BoneIds==null||animation.BoneIds.data_items==null)return;var frame=animation.GetFramePosition(time);
                for(int index=0;index<animation.BoneIds.data_items.Length;index++)
                {
                    var channel=animation.BoneIds.data_items[index];Bone bone;if(!skeleton.BonesMap.TryGetValue(channel.BoneId,out bone))continue;
                    if(channel.Track==1){bone.AnimRotation=animation.EvaluateQuaternion(frame,index,true);driven.Add(bone.Tag);tracks++;}
                    else if(channel.Track==0||channel.Track==2){var v=animation.EvaluateVector4(frame,index,true);var value=new DX.Vector3(v.X,v.Y,v.Z);if(channel.Track==0)bone.AnimTranslation=value;else bone.AnimScale=value;tracks++;}
                }
            };
            var single=clip as ClipAnimation;if(single!=null)animate(single.Animation,single.GetPlaybackTime(0.2));
            var multi=clip as ClipAnimationList;if(multi!=null&&multi.Animations!=null)foreach(var item in multi.Animations)animate(item.Animation,item.GetPlaybackTime(0.2));
            if(tracks==0)throw new InvalidDataException("The sit clip has no supported skeleton tracks.");
            foreach(var bone in skeleton.Bones.Items.Where(bone=>bone.Name.StartsWith("RB_",StringComparison.OrdinalIgnoreCase)&&bone.Name.EndsWith("ThighRoll",StringComparison.OrdinalIgnoreCase)&&!driven.Contains(bone.Tag)))
            {string name="SKEL_"+bone.Name.Substring(3).Replace("Roll","");var thigh=skeleton.Bones.Items.FirstOrDefault(item=>item.Name.Equals(name,StringComparison.OrdinalIgnoreCase));if(thigh!=null)bone.AnimRotation=thigh.AnimRotation;}
            foreach(var bone in skeleton.BonesSorted??skeleton.Bones.Items){bone.UpdateAnimTransform();bone.UpdateSkinTransform();}skeleton.UpdateBoneTransforms();
            var pelvis=skeleton.Bones.Items.FirstOrDefault(bone=>bone.Name.Equals("SKEL_Pelvis",StringComparison.OrdinalIgnoreCase));if(pelvis==null)throw new InvalidDataException("Ped pelvis is missing.");
            var anchor=pelvis.AnimTransform.TranslationVector;
            double handError=FitGamePedHands(skeleton,anchor,fit);
            var debug=new List<string>();debug.AddRange(skeleton.Bones.Items.Where(bone=>bone.Name.Contains("Pelvis")||bone.Name.Contains("Calf")||bone.Name.Contains("Foot")||bone.Name.Contains("Thigh")).Select(bone=>bone.Name+" tag="+bone.Tag+" animated="+(bone.AnimTransform.TranslationVector-anchor)));
            var selected=new List<Drawable>();var overrides=new Dictionary<Drawable,Texture>();var materials=new Vehicle((GameTextures)null);
            foreach(var item in DefaultGamePedComponents(variations))
            {
                string name=item.GetDrawableName(0);var ydd=new YddFile();ydd.Load(File.ReadAllBytes(path(name+".ydd")));
                Drawable drawable;if(ydd.Dict==null||!ydd.Dict.TryGetValue(JenkHash.GenHash(name.ToLowerInvariant()),out drawable))throw new InvalidDataException("Ped component: "+name);
                var ytd=new YtdFile();string tex=item.GetTextureName(0);ytd.Load(File.ReadAllBytes(path(tex+".ytd")));materials.AddTextures(ytd.TextureDict);
                selected.Add(drawable);debug.Add(name);Texture texture;if(ytd.TextureDict.Dict.TryGetValue(JenkHash.GenHash(tex.ToLowerInvariant()),out texture))overrides[drawable]=texture;
            }
            if(selected.Count==0)throw new InvalidDataException("Default ped components were not found.");
            var group=new Model3DGroup();double minZ=Double.PositiveInfinity,maxZ=Double.NegativeInfinity;int vertices=0;
            foreach(var drawable in selected)
            {
                if(drawable.ShaderGroup!=null)materials.AddTextures(drawable.ShaderGroup.TextureDictionary);
                var sourceBones=drawable.Skeleton==null?skeleton.Bones.Items:drawable.Skeleton.Bones.Items;
                var models=drawable.DrawableModels==null?null:drawable.DrawableModels.High;if(models==null)continue;
                foreach(var model in models)foreach(var geometry in model.Geometries)
                {
                    var data=geometry.VertexData;var indices=geometry.IndexBuffer==null?null:geometry.IndexBuffer.Indices;if(data==null||data.Info==null||indices==null)continue;
                    bool skin=model.HasSkin!=0&&(data.Info.Flags&6)==6,uv=(data.Info.Flags&64)!=0,normals=(data.Info.Flags&8)!=0;int wo=data.Info.GetComponentOffset(1),io=data.Info.GetComponentOffset(2);var mesh=new MeshGeometry3D();
                    debug.Add("geometry vertices="+data.VertexCount+" skin="+skin+" bones="+sourceBones.Length+" palette="+(geometry.BoneIds==null?"null":String.Join(",",geometry.BoneIds.Take(12))));
                    for(int vertex=0;vertex<data.VertexCount;vertex++)
                    {
                        var original=data.GetVector3(vertex,0);minZ=Math.Min(minZ,original.Z);maxZ=Math.Max(maxZ,original.Z);var normal=normals?data.GetVector3(vertex,3):DX.Vector3.UnitZ;DX.Vector3 p=DX.Vector3.Zero,n=DX.Vector3.Zero;float total=0;
                        int start=vertex*data.VertexStride;
                        for(int influence=0;influence<(skin?4:1);influence++)
                        {
                            float weight=skin?data.VertexBytes[start+wo+influence]/255f:1;if(weight<=0)continue;int index=skin?data.VertexBytes[start+io+influence]:model.BoneIndex;
                            if(skin&&geometry.BoneIds!=null&&geometry.BoneIds.Length!=sourceBones.Length&&index<geometry.BoneIds.Length)index=geometry.BoneIds[index];
                            Bone bone=null;if(index>=0&&index<sourceBones.Length)skeleton.BonesMap.TryGetValue(sourceBones[index].Tag,out bone);
                            var matrix=bone==null?DX.Matrix.Identity:skin?bone.SkinTransform:bone.AnimTransform;
                            p+=DX.Vector3.TransformCoordinate(original,matrix)*weight;n+=DX.Vector3.TransformNormal(normal,matrix)*weight;total+=weight;
                        }
                        if(total>0){p/=total;n/=total;}else{p=original;n=normal;}p-=anchor;if(n.LengthSquared()>1e-10)n.Normalize();else n=DX.Vector3.UnitZ;
                        if(Single.IsNaN(p.X)||Single.IsNaN(p.Y)||Single.IsNaN(p.Z))throw new InvalidDataException("Non-finite skinned ped vertex.");
                        mesh.Positions.Add(new Point3D(p.X,p.Y,p.Z));mesh.Normals.Add(new Vector3D(n.X,n.Y,n.Z));if(uv){var t=data.GetVector2(vertex,6);mesh.TextureCoordinates.Add(new Point(t.X,t.Y));}else mesh.TextureCoordinates.Add(new Point());
                    }
                    foreach(var index in indices)if(index<data.VertexCount)mesh.TriangleIndices.Add(index);if(mesh.TriangleIndices.Count%3!=0)throw new InvalidDataException("Invalid ped indices.");mesh.Freeze();
                    var reference=DiffuseTexture(geometry.Shader);Texture textureOverride;
                    if(reference!=null&&reference.Name!=null&&reference.Name.StartsWith(drawable.Name.Split('_')[0]+"_diff_",StringComparison.OrdinalIgnoreCase)&&overrides.TryGetValue(drawable,out textureOverride))reference=textureOverride;
                    var material=materials.GamePedMaterial(geometry.Shader,uv,reference);var visual=new GeometryModel3D(mesh,material){BackMaterial=material};visual.Freeze();group.Children.Add(visual);vertices+=data.VertexCount;
                }
            }
            if(group.Children.Count==0||vertices<100)throw new InvalidDataException("Ped has no rendered meshes.");group.Freeze();double height=maxZ-minZ;
            debug.Add("Missing textures: "+String.Join(", ",materials.MissingTextures));
            return new GamePedPose{Ped=ped,HandIk=fit!=null,HandError=handError,Model=group,Definition=definition,Assets=files,Height=height,Vertices=vertices,Tracks=tracks,Debug=String.Join(Environment.NewLine,debug)};
        }
    }
}
