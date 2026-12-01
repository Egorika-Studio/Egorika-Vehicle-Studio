using System;
using System.IO;
using System.Linq;

namespace SentinelViewer
{
    sealed partial class GameTextures
    {
        internal void InspectSeatingSources(string directory)
        {
            Directory.CreateDirectory(directory);
            var definition=ResolveGameSeat("youga3","seat_dside_f",this,null,null);definition.Xml().Save(Path.Combine(directory,"seat-definition.xml"));
            string metadata=CacheSeatingAsset(GamePedPose.PedName+".ymt",directory);
            var assets=Vehicle.GamePedAssetNames(metadata,definition.Dictionary).Select(name=>CacheSeatingAsset(name,directory,name.EndsWith(".ydd")||name.EndsWith(".ytd")?GamePedPose.PedName:null)).ToArray();
            var pose=Vehicle.ReadGamePedPose(assets,definition);
            File.WriteAllText(Path.Combine(directory,"pose.txt"),"Ped="+GamePedPose.PedName+" Meshes="+pose.Model.Children.Count+" Vertices="+pose.Vertices+" Tracks="+pose.Tracks+" NativeHeight="+pose.Height+" Bounds="+pose.Model.Bounds+Environment.NewLine+pose.Debug);
            Viewer.RenderGamePedInspection(pose,Path.Combine(directory,"game-ped.png"));
        }
    }
}