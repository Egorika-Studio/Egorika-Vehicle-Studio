using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void PatchProjectZip(string path,string name,uint length)
        {
            byte[] data=File.ReadAllBytes(path);bool found=false;
            for(int i=0;i<data.Length-46;i++)if(BitConverter.ToUInt32(data,i)==0x02014b50&&i+46+BitConverter.ToUInt16(data,i+28)<=data.Length&&System.Text.Encoding.UTF8.GetString(data,i+46,BitConverter.ToUInt16(data,i+28))==name){Array.Copy(BitConverter.GetBytes(length),0,data,i+24,4);found=true;break;}
            if(!found)throw new Exception("ZIP test header missing.");File.WriteAllBytes(path,data);
        }
        static void CheckProjectSafety(string normal,string high,string[] textures,List<string> lines)
        {
            string root=Path.Combine(StudioPaths.Root,"project-safety-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            string source=Path.Combine(root,"source.yft"),good=Path.Combine(root,"good.egvehicle");File.Copy(normal,source);
            var view=new Viewer();
            try
            {
                view.Load(source,high,textures);view.tuningEditor.LoadCarcols(Path.Combine(Path.GetDirectoryName(normal),"carcols.meta"),false);view.UpdateTuningTree();bool result=false;CompleteProjectCheck(async()=>result=await view.SaveProjectAsync(false,good));if(!result)throw new Exception(view.status.Text);
                string destination=Path.Combine(root,"existing.egvehicle");File.Copy(good,destination);File.WriteAllText(destination+".bak","existing backup");byte[] old=File.ReadAllBytes(destination),backup=File.ReadAllBytes(destination+".bak");
                File.Move(source,source+".moved");try{CompleteProjectCheck(async()=>result=await view.SaveProjectAsync(false,destination));if(result||!old.SequenceEqual(File.ReadAllBytes(destination))||!backup.SequenceEqual(File.ReadAllBytes(destination+".bak")))throw new Exception("Missing asset overwrote the project or backup.");}finally{File.Move(source+".moved",source);}
                view.EnsureEditBaseline();view.paintFields[1].Text="#123456";view.ApplyPaint();view.wheelDiameter=1.15;view.frontStance.Camber=-4;view.RecordEditHistory();
                var previousVehicle=view.vehicle;var editor=view.tuningEditor;var state=view.CaptureEditState();string previousPath=view.projectPath,previousNormal=view.currentNormal;int cursor=view.editCursor,count=view.editSteps.Count;var baseline=view.editBaseline;var tuningNodes=view.tuningTree.Items.Cast<object>().ToArray();
                // Rollback must use the resident old scene, even if its model file has gone away.
                File.Move(source,source+".moved");
                try
                {
                    foreach(string phase in new[]{"model","restored"})
                    {
                        view.ProjectOpenCheckpoint=current=>{if(current==phase)throw new IOException("Injected project application failure: "+phase);};
                        CompleteProjectCheck(async()=>result=await view.OpenProjectAsync(good,false));
                        if(result||view.vehicle!=previousVehicle||view.tuningEditor!=editor||view.projectPath!=previousPath||view.currentNormal!=previousNormal||view.paintFields[1].Text!="#123456"||view.editCursor!=cursor||view.editSteps.Count!=count||view.editBaseline!=baseline||!tuningNodes.SequenceEqual(view.tuningTree.Items.Cast<object>())||!XNode.DeepEquals(state.Xml,view.CaptureEditState().Xml))throw new Exception("Late project failure did not restore live scene/editor/history/paths: "+phase+"; "+view.status.Text);
                    }
                }
                finally{view.ProjectOpenCheckpoint=null;File.Move(source+".moved",source);}
                lines.Add("PASS project transactions: missing source preserves destination and backup; injected model/restored failures retain the resident scene, same editor, unsaved paint/stance, history and paths even after the old YFT disappears.");
            }
            finally{view.sessionSavedForClose=true;view.Close();}
            string archive=Path.Combine(root,"size.egvehicle");
            using(var zip=ZipFile.Open(archive,ZipArchiveMode.Create))
            {
                using(var stream=zip.CreateEntry("project.xml").Open())new XElement("EgorikaVehicleProject",new XAttribute("version",1),Attr("model","assets/1/normal.yft")).Save(stream);
                using(var stream=zip.CreateEntry("assets/1/normal.yft",CompressionLevel.Optimal).Open()){byte[] block=new byte[65536];for(int i=0;i<256;i++)stream.Write(block,0,block.Length);}
            }
            string output=Path.Combine(root,"normal");ExtractProject(archive,output,new List<string>());if(new FileInfo(Path.Combine(output,"1/normal.yft")).Length!=16*1024*1024)throw new Exception("Ordinary compressed 16 MiB asset was rejected.");
            PatchProjectZip(archive,"assets/1/normal.yft",0xF0000000);string oversized=Path.Combine(root,"oversized");bool rejected=false;try{ExtractProject(archive,oversized,new List<string>());}catch(InvalidDataException){rejected=true;}if(!rejected||Directory.Exists(oversized))throw new Exception("Declared oversized asset was not rejected before extraction.");
            using(var input=new MemoryStream(new byte[65536]))using(var target=new MemoryStream()){rejected=false;try{ProjectArchive.Copy(input,target,1024,1024);}catch(InvalidDataException){rejected=true;}if(!rejected||target.Length!=0)throw new Exception("Actual streamed byte limit failed.");}
            string malformed=Path.Combine(root,"missing.egvehicle");using(var zip=ZipFile.Open(malformed,ZipArchiveMode.Create))using(var stream=zip.CreateEntry("project.xml").Open())new XElement("EgorikaVehicleProject",new XAttribute("version",1),Attr("model","assets/1/missing.yft")).Save(stream);
            string partial=Path.Combine(root,"partial");rejected=false;try{ExtractProject(malformed,partial,new List<string>());}catch(InvalidDataException){rejected=true;}if(!rejected||Directory.Exists(partial))throw new Exception("Failed extraction retained partial staging.");
            string sentinel=Path.Combine(output,"keep.txt");File.WriteAllText(sentinel,"unchanged");rejected=false;try{ExtractProject(malformed,output,new List<string>());}catch(InvalidDataException){rejected=true;}if(!rejected||File.ReadAllText(sentinel)!="unchanged")throw new Exception("Extractor touched a preexisting directory.");
            string nested=String.Concat(Enumerable.Repeat("<n>",140))+String.Concat(Enumerable.Repeat("</n>",140));using(var input=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(nested))){rejected=false;try{ProjectArchive.ReadXml(input,1024*1024);}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("XML nesting limit failed.");}
            var embedded=new XElement("EgorikaVehicleProject",new XElement("extensionState","preserve"));rejected=false;try{ValidateProjectState(embedded);}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Unknown project state was silently discarded.");
            embedded=new XElement("EgorikaVehicleProject",new XElement("comparisonVariations",nested));rejected=false;try{ValidateProjectState(embedded);}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Escaped comparison XML bypassed depth limits.");
            string total=Path.Combine(root,"aggregate.egvehicle");using(var zip=ZipFile.Open(total,ZipArchiveMode.Create)){using(var stream=zip.CreateEntry("project.xml").Open())new XElement("EgorikaVehicleProject",new XAttribute("version",1)).Save(stream);for(int i=1;i<=9;i++)using(var stream=zip.CreateEntry("assets/"+i+"/part.yft").Open())stream.WriteByte(0);}
            for(int i=1;i<=9;i++)PatchProjectZip(total,"assets/"+i+"/part.yft",1024U*1024*1024);rejected=false;try{ExtractProject(total,Path.Combine(root,"aggregate"),new List<string>());}catch(InvalidDataException){rejected=true;}if(!rejected||Directory.Exists(Path.Combine(root,"aggregate")))throw new Exception("Aggregate uncompressed limit failed.");
            string countZip=Path.Combine(root,"count.egvehicle");using(var zip=ZipFile.Open(countZip,ZipArchiveMode.Create))for(int i=0;i<=ProjectArchive.EntryLimit;i++)zip.CreateEntry("entry"+i);rejected=false;try{ExtractProject(countZip,Path.Combine(root,"count"),new List<string>());}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Archive entry count limit failed.");
            PatchProjectZip(total,"project.xml",80U*1024*1024);using(var zip=ZipFile.OpenRead(total)){rejected=false;try{ProjectArchive.Manifest(zip.GetEntry("project.xml"));}catch(InvalidDataException){rejected=true;}if(!rejected)throw new Exception("Manifest byte limit failed.");}
            lines.Add("PASS project archive bounds: valid 16 MiB compressed resource retained, oversized declared entry rejected before staging, actual read cap, XML depth cap, failed-stage cleanup and preexisting-directory preservation.");
        }
    }
}
