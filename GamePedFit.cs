using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using DX=SharpDX;

namespace SentinelViewer
{
    sealed class GamePedFit { internal DX.Vector3 Left,Right; }
    sealed partial class Vehicle
    {
        internal GamePedFit DriverHandTargets(string seat,string level)
        {
            if(!String.Equals(seat,"seat_dside_f",StringComparison.OrdinalIgnoreCase))return null;
            var wheel=Bones.FirstOrDefault(pair=>pair.Value.Name.Equals("steeringwheel",StringComparison.OrdinalIgnoreCase));
            var seatBone=Bones.FirstOrDefault(pair=>pair.Value.Name.Equals(seat,StringComparison.OrdinalIgnoreCase));
            if(wheel.Value==null||seatBone.Value==null||!Levels.ContainsKey(level))return null;
            var points=Levels[level].Where(piece=>piece.Bone==wheel.Key).SelectMany(piece=>((MeshGeometry3D)piece.Model.Geometry).Positions).ToArray();
            if(points.Length<12)return null;
            double min=points.Min(p=>p.X),max=points.Max(p=>p.X),radius=(max-min)/2;
            if(radius<0.08||radius>0.45)return null;
            // The rim's left/right span is stable even when the mesh includes a long column.
            double middle=(min+max)/2;
            var sides=points.Where(p=>Math.Abs(p.X-middle)>radius*0.75).ToArray();
            var center=new Point3D(middle,sides.Average(p=>p.Y),sides.Average(p=>p.Z));
            // Fit the rim tilt from its Y/Z covariance, excluding the steering column.
            var rim=points.Where(p=>Math.Abs(p.X-middle)>radius*0.3).ToArray();
            double yy=0,yz=0,zz=0;foreach(var p in rim){double y=p.Y-center.Y,z=p.Z-center.Z;yy+=y*y;yz+=y*z;zz+=z*z;}
            double angle=0.5*Math.Atan2(2*yz,yy-zz);var up=new Vector3D(0,Math.Cos(angle),Math.Sin(angle));if(up.Z<0)up=-up;
            if(Math.Abs(up.Z)<0.05)up=new Vector3D(0,1,0);
            var origin=BonePosition(seatBone.Key,level);var inverse=BoneOrientation(seatBone.Key,level);inverse.Invert();
            Func<double,DX.Vector3> target=sign=>{var p=center+new Vector3D(sign*radius*0.85,0,0)+up*(radius*0.5268);var v=inverse.Transform(p-origin);return new DX.Vector3((float)v.X,(float)v.Y,(float)v.Z);};
            return new GamePedFit{Left=target(-1),Right=target(1)};
        }
        static void UpdatePedBones(Skeleton skeleton)
        {
            foreach(var bone in skeleton.BonesSorted??skeleton.Bones.Items){bone.UpdateAnimTransform();bone.UpdateSkinTransform();}skeleton.UpdateBoneTransforms();
        }
        static DX.Matrix RotationOnly(DX.Matrix m) {m.TranslationVector=DX.Vector3.Zero;return m;}
        static void AimPedBone(Skeleton skeleton,Bone bone,DX.Vector3 from,DX.Vector3 to)
        {
            if(from.LengthSquared()<1e-9||to.LengthSquared()<1e-9)return;from.Normalize();to.Normalize();
            var axis=DX.Vector3.Cross(from,to);float dot=Math.Max(-1,Math.Min(1,DX.Vector3.Dot(from,to)));
            if(axis.LengthSquared()<1e-10)return;axis.Normalize();
            var delta=DX.Matrix.RotationAxis(axis,(float)Math.Acos(dot));
            var world=RotationOnly(bone.AnimTransform)*delta;
            var parent=bone.Parent==null?DX.Matrix.Identity:RotationOnly(bone.Parent.AnimTransform);
            bone.AnimRotation=DX.Quaternion.RotationMatrix(world*DX.Matrix.Invert(parent));UpdatePedBones(skeleton);
        }
        static double FitGamePedHands(Skeleton skeleton,DX.Vector3 anchor,GamePedFit fit)
        {
            if(fit==null)return 0;double error=0;
            foreach(string side in new[]{"L","R"})
            {
                Func<string,Bone> find=name=>skeleton.Bones.Items.FirstOrDefault(candidate=>candidate.Name.Equals("SKEL_"+side+"_"+name,StringComparison.OrdinalIgnoreCase));
                var upper=find("UpperArm");var lower=find("Forearm");var hand=find("Hand");if(upper==null||lower==null||hand==null)continue;
                var shoulder=upper.AnimTransform.TranslationVector;var elbow=lower.AnimTransform.TranslationVector;var wrist=hand.AnimTransform.TranslationVector;
                var target=(side=="L"?fit.Left:fit.Right)+anchor;
                // The hand bone is at the wrist; keep the palm slightly beyond it on the rim.
                var inward=shoulder-target;if(inward.LengthSquared()>1e-9){inward.Normalize();target+=inward*0.035f;}
                float a=(elbow-shoulder).Length(),b=(wrist-elbow).Length();var dir=target-shoulder;float distance=dir.Length();if(distance<1e-6||a<1e-5||b<1e-5)continue;dir/=distance;
                float reach=Math.Max(Math.Abs(a-b)+0.0001f,Math.Min(a+b-0.0001f,distance));
                var bend=elbow-shoulder-dir*DX.Vector3.Dot(elbow-shoulder,dir);
                if(bend.LengthSquared()<1e-8)bend=DX.Vector3.Cross(dir,DX.Vector3.UnitZ);if(bend.LengthSquared()<1e-8)bend=DX.Vector3.UnitX;bend.Normalize();
                float along=(a*a+reach*reach-b*b)/(2*reach);float height=(float)Math.Sqrt(Math.Max(0,a*a-along*along));
                var desiredElbow=shoulder+dir*along+bend*height;
                AimPedBone(skeleton,upper,elbow-shoulder,desiredElbow-shoulder);
                elbow=lower.AnimTransform.TranslationVector;wrist=hand.AnimTransform.TranslationVector;
                AimPedBone(skeleton,lower,wrist-elbow,shoulder+dir*reach-elbow);
                error=Math.Max(error,(hand.AnimTransform.TranslationVector-target).Length());
            }
            return error;
        }
        Material GamePedMaterial(ShaderFX shader,bool uv,TextureBase reference)
        {
            Texture texture=reference as Texture;if(texture==null&&reference!=null)textures.TryGetValue(reference.NameHash,out texture);
            if(texture==null||!uv)return MaterialFor(shader,uv,false,reference);
            var pixels=DDSIO.GetPixels(texture,0);
            // Opaque ped programs use diffuse alpha for shader data, not surface opacity.
            if(shader==null||shader.RenderBucket==0)for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;
            var bitmap=TextureBitmap(texture,pixels);bitmap.Freeze();var brush=new ImageBrush(bitmap){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,1,1)};brush.Freeze();
            var material=new DiffuseMaterial(brush);material.Freeze();return material;
        }
    }
}
