using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;

namespace SentinelViewer
{
    sealed class GameSeatDefinition
    {
        internal string Model, Layout, Seat, ClipSet, Dictionary, Clip;
        internal XElement Xml() { return new XElement("gameSeat",new XAttribute("model",Model),new XAttribute("layout",Layout),new XAttribute("seat",Seat),new XAttribute("clipSet",ClipSet),new XAttribute("dictionary",Dictionary),new XAttribute("clip",Clip)); }
        internal static GameSeatDefinition Read(XElement node) { return node==null?null:new GameSeatDefinition{Model=(string)node.Attribute("model"),Layout=(string)node.Attribute("layout"),Seat=(string)node.Attribute("seat"),ClipSet=(string)node.Attribute("clipSet"),Dictionary=(string)node.Attribute("dictionary"),Clip=(string)node.Attribute("clip")}; }
    }
    sealed partial class GameTextures
    {
        readonly object seatingGate=new object();
        RpfFileEntry[] seatingFiles;
        readonly RpfFile seatingSourceRoot;
        Dictionary<string,XElement> seatingRecords;
        Dictionary<uint,XElement> seatingClipSets;
        RpfFileEntry[] SeatingFiles()
        {
            if(seatingFiles==null)seatingFiles=archives.AllNoModRpfs!=null&&archives.AllNoModRpfs.Any()?archives.AllNoModRpfs.SelectMany(archive=>archive.AllEntries.OfType<RpfFileEntry>()).ToArray():seatingSourceRoot!=null?Flatten(seatingSourceRoot).SelectMany(archive=>archive.AllEntries.OfType<RpfFileEntry>()).ToArray():metadata.Select(entry=>entry.File).Distinct().SelectMany(archive=>archive.AllEntries.OfType<RpfFileEntry>()).ToArray();
            return seatingFiles;
        }
        static XDocument SeatingXml(RpfFileEntry entry)
        {
            byte[] bytes=entry.File.ExtractFile(entry); if(entry.Name.EndsWith(".ymt",StringComparison.OrdinalIgnoreCase)){string ignored;return XDocument.Parse(MetaXml.GetXml(entry,bytes,out ignored,""));}
            return XDocument.Parse(System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        }
        static void AddSeatingRecords(Dictionary<string,XElement> records,XDocument doc)
        {
            if(doc==null||doc.Root==null)return;foreach(var record in doc.Root.Elements().SelectMany(section=>section.Elements("Item")).Where(item=>item.Element("Name")!=null))records[((string)record.Element("Name")).Trim()]=new XElement(record);
        }
        Dictionary<string,XElement> SeatingRecords()
        {
            if(seatingRecords==null){var result=new Dictionary<string,XElement>(StringComparer.OrdinalIgnoreCase);foreach(var entry in metadata.Where(entry=>entry.Name.Equals("vehiclelayouts.meta",StringComparison.OrdinalIgnoreCase)).OrderBy(Priority))AddSeatingRecords(result,SeatingXml(entry));seatingRecords=result;}return seatingRecords;
        }
        internal bool HasSeatingLayout(string layout) { lock(seatingGate)return SeatingRecords().ContainsKey(layout); }
        internal static uint SeatingHash(string name)
        {
            uint hash;if(name!=null&&name.StartsWith("hash_",StringComparison.OrdinalIgnoreCase)&&UInt32.TryParse(name.Substring(5),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out hash))return hash;
            return JenkHash.GenHash((name??"").ToLowerInvariant());
        }
        Dictionary<uint,XElement> SeatingClipSets()
        {
            if(seatingClipSets==null)
            {
                var result=new Dictionary<uint,XElement>();
                foreach(var entry in SeatingFiles().Where(entry=>entry.Name.Equals("clip_sets.ymt",StringComparison.OrdinalIgnoreCase)||entry.Name.Equals("clip_sets.xml",StringComparison.OrdinalIgnoreCase)).OrderBy(Priority))
                    foreach(var item in SeatingXml(entry).Root.DescendantsAndSelf().Where(node=>node.Name.LocalName.Equals("clipSets",StringComparison.OrdinalIgnoreCase)).Elements("Item")){string key=(string)item.Attribute("key")??(string)item.Element("Name");if(!String.IsNullOrWhiteSpace(key))result[SeatingHash(key)]=new XElement(item);}
                seatingClipSets=result;
            }
            return seatingClipSets;
        }
        internal GameSeatDefinition ResolveGameSeat(string model,string seat,GameTextures installed,XDocument localVehicles,XDocument localLayouts,bool female=false)
        {
            var records=new Dictionary<string,XElement>(StringComparer.OrdinalIgnoreCase);
            if(installed!=null&&installed!=this)lock(installed.seatingGate)foreach(var pair in installed.SeatingRecords())records[pair.Key]=pair.Value;
            lock(seatingGate)foreach(var pair in SeatingRecords())records[pair.Key]=pair.Value;
            AddSeatingRecords(records,localLayouts);
            string layout=null;
            if(localVehicles!=null)layout=(string)localVehicles.Descendants("InitDatas").Elements("Item").FirstOrDefault(item=>String.Equals((string)item.Element("modelName"),model,StringComparison.OrdinalIgnoreCase)).ElementOrNull("layout");
            if(String.IsNullOrWhiteSpace(layout)){var info=catalog.Info(model);layout=info==null?null:info.Layout;}
            if(String.IsNullOrWhiteSpace(layout)&&installed!=null){var info=installed.catalog.Info(model);layout=info==null?null:info.Layout;}
            XElement layoutRecord;if(String.IsNullOrWhiteSpace(layout)||!records.TryGetValue(layout,out layoutRecord))throw new InvalidDataException(Ui.Text("Не найден layout автомобиля в vehicles.meta / vehiclelayouts.meta.","Vehicle layout was not found in vehicles.meta / vehiclelayouts.meta."));
            XElement seatAnim=null;
            foreach(var row in layoutRecord.Descendants("Seats").Elements("Item"))
            {
                XElement info;string reference=(string)(row.Element("SeatInfo")==null?null:row.Element("SeatInfo").Attribute("ref"));
                if(reference==null||!records.TryGetValue(reference,out info)||!String.Equals((string)info.Element("SeatBoneName"),seat,StringComparison.OrdinalIgnoreCase))continue;
                string animation=(string)(row.Element("SeatAnimInfo")==null?null:row.Element("SeatAnimInfo").Attribute("ref"));if(animation!=null)records.TryGetValue(animation,out seatAnim);break;
            }
            if(seatAnim==null)throw new InvalidDataException(Ui.Text("В layout нет анимации выбранного сиденья.","The layout has no animation for the selected seat."));
            string mapName=(string)(seatAnim.Element("InsideClipSetMap")==null?null:seatAnim.Element("InsideClipSetMap").Attribute("ref"));XElement map;
            if(mapName==null||!records.TryGetValue(mapName,out map))throw new InvalidDataException("InsideClipSetMap: "+mapName);
            var maps=map.Descendants("Maps").Elements("Item").ToArray();var standard=(female?maps.FirstOrDefault(item=>((string)item.Element("ConditionFlags")??"").IndexOf("Female",StringComparison.OrdinalIgnoreCase)>=0):null)??maps.FirstOrDefault(item=>String.IsNullOrWhiteSpace((string)item.Element("ConditionFlags")))??maps.FirstOrDefault();
            string clipSet=female?(string)seatAnim.Element("FemaleClipSet"):null;if(String.IsNullOrWhiteSpace(clipSet))clipSet=standard==null?null:(string)standard.Element("ClipSetId");if(String.IsNullOrWhiteSpace(clipSet))throw new InvalidDataException("ClipSetId: "+mapName);
            var game=installed??this;return game.ResolveSeatClip(new GameSeatDefinition{Model=model,Layout=layout,Seat=seat,ClipSet=clipSet},this);
        }
        GameSeatDefinition ResolveSeatClip(GameSeatDefinition definition,GameTextures source)
        {
            var sets=new Dictionary<uint,XElement>();lock(seatingGate)foreach(var pair in SeatingClipSets())sets[pair.Key]=pair.Value;
            if(source!=this)lock(source.seatingGate)foreach(var pair in source.SeatingClipSets())sets[pair.Key]=pair.Value;
            uint key=SeatingHash(definition.ClipSet);var visited=new HashSet<uint>();
            while(visited.Add(key))
            {
                XElement set;if(!sets.TryGetValue(key,out set))break;
                var items=set.Element("clipItems");var sit=items==null?null:items.Elements("Item").FirstOrDefault(item=>SeatingHash((string)item.Attribute("key"))==SeatingHash("sit"));
                string dictionary=(string)set.Element("clipDictionaryName");
                if(!String.IsNullOrWhiteSpace(dictionary)&&SeatingHash(dictionary)!=0)
                {
                    var files=(source==this?Enumerable.Empty<RpfFileEntry>():source.SeatingFiles().OrderByDescending(Priority)).Concat(SeatingFiles().OrderByDescending(Priority));
                    var file=files.FirstOrDefault(entry=>entry.Name.EndsWith(".ycd",StringComparison.OrdinalIgnoreCase)&&SeatingHash(Path.GetFileNameWithoutExtension(entry.Name))==SeatingHash(dictionary));
                    if(file!=null){definition.Dictionary=Path.GetFileNameWithoutExtension(file.Name);definition.Clip=sit==null?"sit":(string)sit.Element("clipName")??"sit";return definition;}
                }
                string fallback=(string)set.Element("fallbackId");if(String.IsNullOrWhiteSpace(fallback))break;key=SeatingHash(fallback);
            }
            throw new InvalidDataException(Ui.Text("Не найдена игровая анимация sit для clipset: ","The game's sit animation was not found for clipset: ")+definition.ClipSet);
        }
        internal string CacheSeatingAsset(string filename,string directory,string ped=null)
        {
            Directory.CreateDirectory(directory);string path=Path.Combine(directory,Path.GetFileName(filename));if(File.Exists(path))return path;
            var entry=SeatingFiles().OfType<RpfResourceFileEntry>().Where(file=>file.Name.Equals(filename,StringComparison.OrdinalIgnoreCase)&&(ped==null||file.Path.Replace('/','\\').IndexOf("\\"+ped+"\\",StringComparison.OrdinalIgnoreCase)>=0)).OrderByDescending(Priority).FirstOrDefault();
            if(entry==null)throw new FileNotFoundException("GTA V: "+filename);WriteResource(entry,directory);return path;
        }
    }
    static class SeatingXmlHelpers
    {
        internal static XElement ElementOrNull(this XElement node,string name){return node==null?null:node.Element(name);}
    }
}
