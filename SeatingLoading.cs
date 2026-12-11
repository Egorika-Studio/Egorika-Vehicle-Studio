using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        GameTextures characterArchive;
        GamePedPose characterPose;
        readonly Dictionary<string,GamePedPose> characterPoses=new Dictionary<string,GamePedPose>(StringComparer.Ordinal);
        string characterResolvedKey,characterFailedKey;
        readonly HashSet<string> characterFailedKeys=new HashSet<string>(StringComparer.Ordinal);
        bool characterLoading;
        Task characterLoadTask;
        int characterEpoch;
        TextBlock characterStatusLabel;
        string characterStatus="";
        GameSeatDefinition characterSavedDefinition;
        string[] projectCharacterAssets=new string[0];
        string projectCharacterPed=GamePedPose.PedName;
        readonly Dictionary<string,GameSeatDefinition> characterSavedDefinitions=new Dictionary<string,GameSeatDefinition>(StringComparer.OrdinalIgnoreCase);
        string SeatingModelName { get { string name=Path.GetFileNameWithoutExtension(currentNormal??currentHigh??"");return name.EndsWith("_hi",StringComparison.OrdinalIgnoreCase)?name.Substring(0,name.Length-3):name; } }
        static string SeatingCacheKey(string value) { using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-",""); }
        void SeatingStatus(string text){characterStatus=text;if(characterStatusLabel!=null){characterStatusLabel.Text=text;characterStatusLabel.ToolTip=text;}}
        static void ReadLocalSeating(string folder,string model,ref XDocument vehicles,ref XDocument layouts)
        {
            if(!Directory.Exists(folder))return;
            if(vehicles==null)foreach(string file in Directory.GetFiles(folder,"vehicles.meta",System.IO.SearchOption.AllDirectories))
            {var doc=VehicleMetadata.Read(file);if(doc.Descendants("InitDatas").Elements("Item").Any(item=>String.Equals((string)item.Element("modelName"),model,StringComparison.OrdinalIgnoreCase))){vehicles=doc;break;}}
            if(layouts==null){var sections=new XElement("definitions");foreach(string file in Directory.GetFiles(folder,"vehiclelayouts.meta",System.IO.SearchOption.AllDirectories)){var doc=VehicleMetadata.Read(file);foreach(var section in doc.Root.Elements())sections.Add(new XElement(section));}if(sections.HasElements)layouts=new XDocument(sections);}
        }
        async Task LoadCharacterPose(string key,Vehicle expected,string seat)
        {
            characterLoading=true;SeatingStatus(Ui.Text("Загрузка персонажа и посадки из GTA V…","Loading the GTA V character and seating pose…"));
            int epoch=characterEpoch;
            string model=SeatingModelName,folder=packageFolder??Path.GetDirectoryName(currentNormal),cache=StudioPaths.Setting("characters"),gameSetting=StudioPaths.Setting("gta-folder.txt");
            string ped=characterPed;var fit=expected.DriverHandTargets(seat,(string)levels.SelectedItem);
            var knownGame=gameTextures??characterArchive;var source=sourceArchives;GameSeatDefinition saved;characterSavedDefinitions.TryGetValue(seat,out saved);saved=saved??characterSavedDefinition;var embedded=projectCharacterAssets.Where(path=>projectCharacterPed==ped||Path.GetExtension(path).Equals(".ycd",StringComparison.OrdinalIgnoreCase)).ToArray();
            XDocument vehicles=null,layouts=null;var packItem=vehiclePack.FirstOrDefault(item=>item.Name.Equals(model,StringComparison.OrdinalIgnoreCase));
            if(packItem!=null){XDocument doc;if(packItem.Meta.TryGetValue("vehicles.meta",out doc))vehicles=new XDocument(doc);if(packItem.Meta.TryGetValue("vehiclelayouts.meta",out doc))layouts=new XDocument(doc);}
            GameTextures loadedGame=null;
            try
            {
                var pose=await Task.Run(()=>
                {
                    ReadLocalSeating(folder,model,ref vehicles,ref layouts);
                    string scope=source==null||source.OriginRpf==null?"game":source.OriginRpf+"|"+File.GetLastWriteTimeUtc(source.OriginRpf).Ticks;
                    string assetFolder=Path.Combine(cache,SeatingCacheKey(scope).Substring(0,20),ped);Directory.CreateDirectory(assetFolder);
                    string definitionPath=Path.Combine(assetFolder,SeatingCacheKey(model.ToLowerInvariant()+"|"+seat.ToLowerInvariant())+".xml");
                    var definition=saved!=null&&String.Equals(saved.Model,model,StringComparison.OrdinalIgnoreCase)&&String.Equals(saved.Seat,seat,StringComparison.OrdinalIgnoreCase)?saved:null;
                    if(definition==null&&File.Exists(definitionPath))definition=GameSeatDefinition.Read(XElement.Load(definitionPath));
                    string gamePath=File.Exists(gameSetting)?File.ReadAllText(gameSetting).Trim():null;
                    string variationFile=embedded.FirstOrDefault(path=>File.Exists(path)&&Path.GetFileName(path).Equals(ped+".ymt",StringComparison.OrdinalIgnoreCase));
                    bool portable=definition!=null&&variationFile!=null&&Vehicle.GamePedAssetNames(variationFile,definition.Dictionary,ped).All(name=>embedded.Any(path=>File.Exists(path)&&Path.GetFileName(path).Equals(name,StringComparison.OrdinalIgnoreCase)));
                    if(!portable)
                    {
                        if(knownGame==null&&Directory.Exists(gamePath))knownGame=loadedGame=LoadGameArchives(gamePath).GetAwaiter().GetResult();
                        if(source!=null||knownGame!=null)
                        {
                            // A cached complete pose can still be used with a standalone DLC offline.
                            // Its layout usually refers to definitions in the base game.
                            string localLayout=vehicles==null?null:(string)vehicles.Descendants("InitDatas").Elements("Item").FirstOrDefault(item=>String.Equals((string)item.Element("modelName"),model,StringComparison.OrdinalIgnoreCase)).ElementOrNull("layout");
                            bool cachedOffline=definition!=null&&knownGame==null&&layouts==null&&(String.IsNullOrWhiteSpace(localLayout)||String.Equals(localLayout,definition.Layout,StringComparison.OrdinalIgnoreCase))&&!source.HasSeatingLayout(definition.Layout);
                            if(!cachedOffline)definition=(source??knownGame).ResolveGameSeat(model,seat,knownGame,vehicles,layouts,ped==GamePedPose.FemalePed);
                        }
                    }
                    if(definition==null)throw new InvalidDataException(Ui.Text("Укажите GTA V в настройках, чтобы загрузить игрового персонажа и layout.","Set the GTA V path in Settings to load the game character and layout."));
                    Func<string,string> ensure=name=>
                    {
                        string file=embedded.FirstOrDefault(path=>File.Exists(path)&&Path.GetFileName(path).Equals(name,StringComparison.OrdinalIgnoreCase));
                        if(file==null){file=Path.Combine(assetFolder,name);if(!File.Exists(file))
                        {
                            if(knownGame==null&&Directory.Exists(gamePath))knownGame=loadedGame=LoadGameArchives(gamePath).GetAwaiter().GetResult();
                            string scopePed=name.EndsWith(".ydd",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".ytd",StringComparison.OrdinalIgnoreCase)?ped:null;
                            bool found=false;if(source!=null)try{file=source.CacheSeatingAsset(name,assetFolder,scopePed);found=true;}catch(FileNotFoundException){}
                            if(!found){if(knownGame==null)throw new FileNotFoundException("GTA V: "+name);file=knownGame.CacheSeatingAsset(name,assetFolder,scopePed);}
                        }}
                        return file;
                    };
                    variationFile=variationFile??ensure(ped+".ymt");
                    var paths=Vehicle.GamePedAssetNames(variationFile,definition.Dictionary,ped).Select(ensure).ToArray();
                    var result=Vehicle.ReadGamePedPose(paths,definition,ped,fit);definition.Xml().Save(definitionPath);return result;
                });
                if(epoch==characterEpoch){foreach(string stale in characterPoses.Keys.Where(candidate=>!characterSeats.Any(selected=>candidate==CharacterKey(selected))).Take(Math.Max(0,characterPoses.Count-31)).ToArray())characterPoses.Remove(stale);characterPoses[key]=pose;}
                if(vehicle==expected&&epoch==characterEpoch){characterPose=pose;characterResolvedKey=key;characterSavedDefinition=pose.Definition;characterSavedDefinitions[seat]=pose.Definition;characterFailedKey=null;characterFailedKeys.Remove(key);if(showCharacter.IsChecked==true)SeatingStatus(pose.Definition.Layout+" → "+pose.Definition.Dictionary+" / "+pose.Definition.Clip);}
            }
            catch(Exception ex){if(epoch==characterEpoch){characterFailedKey=key;characterFailedKeys.Add(key);if(showCharacter.IsChecked==true)SeatingStatus(ex.Message);}}
            finally{if(loadedGame!=null)characterArchive=loadedGame;characterLoading=false;UpdateCharacterPreview();}
        }
        string[] CurrentCharacterAssets() { return showCharacter.IsChecked!=true?new string[0]:characterPoses.Where(pair=>characterSeats.Any(seat=>pair.Key==CharacterKey(seat))).SelectMany(pair=>pair.Value.Assets).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); }
    }
}
