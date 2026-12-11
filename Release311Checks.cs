using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckRelease311(string normal,List<string> lines)
        {
            File.WriteAllText(StudioPaths.Setting("release311-progress.txt"),"Start\n");var view=new Viewer();
            try
            {
                view.Load(normal,null,Directory.GetFiles(Path.GetDirectoryName(normal),"*.ytd"));view.EnsureTuningEditor(null);view.EnsureVehicleMetadata();File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Loaded\n");
                if(view.tuningEditor.PreviewParts.Length==0)view.tuningEditor.ImportPart(normal);
                if((ReleaseFeatures.EditorAvailable("lights")||VisualDescendants(view.workspaceTabs).OfType<System.Windows.Controls.TextBlock>().Any(t=>t.Text=="Lights")))throw new InvalidDataException("Lighting UI is exposed in release 0.4.1.");
                var part=view.tuningEditor.PreviewParts.Last();view.ResetEditHistory();view.EnsureEditBaseline();
                for(int i=1;i<=23;i++){part.Label="HISTORY_"+i;view.RecordEditHistory();}
                File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Steps="+view.editSteps.Count+"\n");if(view.editSteps.Count!=20||view.editCursor!=20)throw new InvalidDataException("History did not retain exactly 20 actions.");
                File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Applying\n");CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[19].Before);});view.editCursor=19;
                if(view.tuningEditor.PreviewParts.Last().Label!="HISTORY_22")throw new InvalidDataException("Undo did not restore the preceding label.");
                File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Applying\n");CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[19].After);});view.editCursor=20;
                if(view.tuningEditor.PreviewParts.Last().Label!="HISTORY_23")throw new InvalidDataException("Redo did not restore the label.");
                File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Applying\n");CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[19].Before);});view.editCursor=19;view.tuningEditor.PreviewParts.Last().Label="NEW_BRANCH";view.RecordEditHistory();
                File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Steps="+view.editSteps.Count+"\n");if(view.editSteps.Count!=20||view.editCursor!=20||view.editSteps.Last().After.Xml.ToString().Contains("HISTORY_23"))throw new InvalidDataException("History did not discard the redo branch.");
                var data=view.EnsureVehicleMetadata();File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Loaded\n");view.ResetEditHistory();view.EnsureEditBaseline();data.Fields(false,"sirenSettings").Single().Value="7";view.RecordEditHistory();
                File.AppendAllText(StudioPaths.Setting("release311-progress.txt"),"Applying\n");CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[0].Before);});if(view.EnsureVehicleMetadata().Fields(false,"sirenSettings").Single().Value=="7")throw new InvalidDataException("Metadata undo did not restore data.");
                                view.ResetEditHistory();view.EnsureEditBaseline();view.wheelEdits.Add(new WheelRow{CategoryIndex=0,WheelName="history_rim",WheelVariation="history_custom",ModShopLabel="HISTORY",RimRadius="0.4",Imported=true,OriginKey="history-rim",SourceName="history-fixture"});view.RecordEditHistory();
                CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[0].Before);});if(view.wheelEdits.Any(row=>row.WheelName=="history_rim"))throw new InvalidDataException("Wheel undo retained the imported row.");
                CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[0].After);});if(!view.wheelEdits.Any(row=>row.WheelName=="history_rim"&&row.WheelVariation=="history_custom"))throw new InvalidDataException("Wheel redo lost the custom binding.");
                view.ResetEditHistory();view.EnsureEditBaseline();double diameter=view.wheelDiameter;view.wheelDiameter=1.2;view.RecordEditHistory();CompleteProjectCheck(async()=>{await view.ApplyEditState(view.editSteps[0].Before);});if(view.wheelDiameter!=diameter)throw new InvalidDataException("Suspension undo failed.");
                var shader=new ShaderFX{Name=new MetaHash(JenkHash.GenHash("vehicle_paint3")),FileName=new MetaHash(JenkHash.GenHash("vehicle_paint3.sps")),ParametersList=new ShaderParametersBlock{Hashes=new[]{(MetaName)JenkHash.GenHash("diffusesampler2")},Parameters=new[]{new ShaderParameter{Data=new TextureBase{Name="custom_livery_name"}}}}};
                if(Vehicle.LiveryTemplateChannel(shader)!=1)throw new InvalidDataException("Layered livery did not select UV2 after arbitrary texture naming.");
                shader.Name=new MetaHash(JenkHash.GenHash("vehicle_paint1"));shader.FileName=new MetaHash(JenkHash.GenHash("vehicle_paint1.sps"));shader.ParametersList.Hashes[0]=(MetaName)JenkHash.GenHash("diffusesampler");((TextureBase)shader.ParametersList.Parameters[0].Data).Name="my_blank";
                if(Vehicle.LiveryTemplateChannel(shader)!=0)throw new InvalidDataException("A blank diffuse texture did not select UV1.");
                ((TextureBase)shader.ParametersList.Parameters[0].Data).Name="vehicle_generic_smallspecmap";if(Vehicle.LiveryTemplateChannel(shader)!=0)throw new InvalidDataException("Paint surfaces with the default white base were lost from the livery template.");
                shader.Name=new MetaHash(JenkHash.GenHash("vehicle_paint4"));shader.FileName=new MetaHash(JenkHash.GenHash("vehicle_paint4.sps"));((TextureBase)shader.ParametersList.Parameters[0].Data).Name="vehicle_generic_carbon";
                if(Vehicle.LiveryTemplateChannel(shader)!=1)throw new InvalidDataException("Fixed-color carbon paint lost its livery UV2.");
                foreach(string program in new[]{"vehicle_mesh","vehicle_interior","vehicle_interior2","vehicle_vehglass","vehicle_tire"})
                {shader.Name=new MetaHash(JenkHash.GenHash(program));shader.FileName=new MetaHash(JenkHash.GenHash(program+".sps"));((TextureBase)shader.ParametersList.Parameters[0].Data).Name="blank";if(Vehicle.LiveryTemplateChannel(shader)!=-1)throw new InvalidDataException("A non-paint shader was accepted because a texture was named blank: "+program);}
                lines.Add("0.4.1: 20-action history, undo/redo, branch replacement, metadata restoration, arbitrary livery names, layered UV2, blank diffuse UV1 and manual-fallback routing passed.");
            }
            finally{view.applyingHistory=true;view.CloseTuningEditor();view.Close();}
        }
    }
}
