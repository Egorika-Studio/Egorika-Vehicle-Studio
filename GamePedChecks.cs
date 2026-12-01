using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static GameTextures seatingCheckGame;
        static GameTextures SeatingCheckArchive()
        {
            if(seatingCheckGame!=null)return seatingCheckGame;string path=Environment.GetEnvironmentVariable("SENTINEL_CHECK_CHARACTER_GAME");return Directory.Exists(path)?seatingCheckGame=new GameTextures(path):null;
        }
        static void CheckLoadCharacter(Viewer view)
        {
            CompleteProjectCheck(async()=>{view.showCharacter.IsChecked=true;view.UpdateCharacterPreview();while(view.characterLoading&&view.characterLoadTask!=null)await view.characterLoadTask;});
        }
        static void CheckGameSeatLayouts(List<string> lines)
        {
            var game=SeatingCheckArchive();if(game==null)throw new InvalidOperationException("Set SENTINEL_CHECK_CHARACTER_GAME for native seating checks.");
            string directory=StudioPaths.Setting("seating-layout-check");Directory.CreateDirectory(directory);
            var van=game.ResolveGameSeat("youga3","seat_dside_f",game,null,null);
            var low=game.ResolveGameSeat("thrax","seat_dside_f",game,null,null);
            if(van.Layout==low.Layout||van.ClipSet==low.ClipSet)throw new InvalidOperationException("Van and low-car seating layouts were not distinguished.");
            var overridden=XDocument.Parse("<CVehicleModelInfo__InitDataList><InitDatas><Item><modelName>youga3</modelName><layout>"+low.Layout+"</layout></Item></InitDatas></CVehicleModelInfo__InitDataList>");
            var custom=game.ResolveGameSeat("youga3","seat_dside_f",game,overridden,null);
            if(custom.Layout!=low.Layout||custom.ClipSet!=low.ClipSet)throw new InvalidOperationException("Local vehicles.meta/layout did not override the stock pose.");
            var definitions=new[]{van,low,game.ResolveGameSeat("youga3","seat_pside_f",game,null,null),game.ResolveGameSeat("youga3","seat_dside_r",game,null,null),game.ResolveGameSeat("youga3","seat_pside_r",game,null,null)};
            foreach(string ped in new[]{GamePedPose.PedName,GamePedPose.FemalePed})
            foreach(var definition in definitions)
            {
                string pedDirectory=Path.Combine(directory,ped);Directory.CreateDirectory(pedDirectory);
                string metadata=game.CacheSeatingAsset(ped+".ymt",pedDirectory);
                var files=Vehicle.GamePedAssetNames(metadata,definition.Dictionary,ped).Select(name=>game.CacheSeatingAsset(name,pedDirectory,name.EndsWith(".ydd")||name.EndsWith(".ytd")?ped:null)).ToArray();
                var pose=Vehicle.ReadGamePedPose(files,definition,ped);
                if(pose.Tracks<10||pose.Vertices<5000||pose.Model.Bounds.IsEmpty)throw new InvalidOperationException("Incomplete native pose: "+definition.Dictionary);
                if(Environment.GetEnvironmentVariable("SENTINEL_CHECK_NO_IMAGE")!="1")RenderGamePedInspection(pose,Path.Combine(pedDirectory,definition.Model+"-"+definition.Seat+".png"));
                File.WriteAllText(Path.Combine(pedDirectory,definition.Model+"-"+definition.Seat+".txt"),"Native height="+pose.Height+Environment.NewLine+pose.Debug);
                lines.Add("Native seating: "+ped+" / "+definition.Model+" / "+definition.Seat+" / "+definition.Layout+" → "+definition.Dictionary+" / "+definition.Clip+"; "+pose.Tracks+" tracks.");
            }
            lines.Add("Native seating: explicit vehicles.meta layout override passed; van/low-car, driver/front passenger/rear passengers resolved and skinned.");
        }
        internal static void RenderGamePedInspection(GamePedPose pose,string file)
        {
            var b=pose.Model.Bounds;var center=new Point3D(b.X+b.SizeX/2,b.Y+b.SizeY/2,b.Z+b.SizeZ/2);var p=center+new Vector3D(2,3,1.2);
            var scene=new Model3DGroup();scene.Children.Add(pose.Model);scene.Children.Add(new AmbientLight(Color.FromRgb(110,110,110)));scene.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-1,-2,-3)));
            var view=new Viewport3D{Width=700,Height=700,Camera=new PerspectiveCamera(p,center-p,new Vector3D(0,0,1),35)};view.Children.Add(new ModelVisual3D{Content=scene});var root=new Border{Background=new SolidColorBrush(Color.FromRgb(43,43,43)),Child=view};root.Measure(new Size(700,700));root.Arrange(new Rect(0,0,700,700));root.UpdateLayout();var bitmap=new RenderTargetBitmap(700,700,96,96,PixelFormats.Pbgra32);bitmap.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create(file))png.Save(output);
        }
    }
}
