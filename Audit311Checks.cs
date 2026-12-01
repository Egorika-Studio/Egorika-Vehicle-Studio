using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Xml.Linq;
using System.Windows;
namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static int CheckAudit311(string normal,string report)
        {
            if(Application.Current==null)new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Ui.UseEnglishForCheck();var lines=new List<string>();bool passed=true;
            Action<string,Action<Viewer>> check=(name,action)=>{var view=new Viewer();try{view.Load(normal,null,Directory.GetFiles(Path.GetDirectoryName(normal),"*.ytd"));view.EnsureTuningEditor(null);view.EnsureVehicleMetadata();view.ResetEditHistory();view.EnsureEditBaseline();action(view);lines.Add("PASS "+name);}catch(Exception ex){passed=false;lines.Add("FAIL "+name+Environment.NewLine+ex);}finally{view.applyingHistory=true;view.CloseTuningEditor();view.Close();}};
            check("Invalid RGB drafts cannot enter undo state",view=>
            {
                view.paintFields[1].Text="not-a-color";var state=view.CaptureEditState();
                if(state.Xml.Element("colors").Elements("color").Single(item=>(int)item.Attribute("layer")==1).Value=="not-a-color")throw new InvalidDataException("Invalid color draft was captured and would be replayed by Undo/Redo.");
            });
            check("Missing wheel assets reject undo without partial changes",view=>
            {
                view.wheelEdits.Add(new WheelRow{CategoryIndex=0,WheelName="audit_rim",WheelVariation="",ModShopLabel="AUDIT",RimRadius="0.4",Imported=true,OriginKey="audit-rim",SourceName="audit-fixture"});
                var before=view.CaptureEditState();var invalid=view.CaptureEditState();
                invalid.Xml.Element("variations").Descendants("sirenSettings").First().SetAttributeValue("value",77);
                invalid.Xml.Element("wheelSettings").Add(new XElement("fit",new XAttribute("axle",1),new XAttribute("row",0),new XAttribute("modelName","audit_rim"),new XAttribute("asset",Path.Combine(StudioPaths.Root,Guid.NewGuid()+".ydr"))));
                bool rejected=false;try{CompleteProjectCheck(async()=>await view.ApplyEditState(invalid));}catch(InvalidDataException){rejected=true;}
                if(!rejected||!XNode.DeepEquals(before.Xml,view.CaptureEditState().Xml)||!view.IsEnabled)throw new InvalidDataException("Failed undo left a partial metadata/wheel state or disabled window.");
            });
            check("A legacy Lights-only workspace has a visible replacement",view=>
            {
                var library=new XElement("workspaces",new XAttribute("format",2),new XAttribute("wheelPacks",1),new XAttribute("active","audit-lights"),new XElement("workspace",new XAttribute("id","audit-lights"),new XAttribute("name","Lights"),new XAttribute("role","lights"),MetadataWorkspaceLayout("lights","lightsXml")));
                view.RestoreWorkspaceLibrary(library);
                if(view.activeWorkspace.Role=="lights"||view.panes.Any(pane=>pane.Kind=="lights"||pane.Kind=="lightsXml"))throw new InvalidDataException("The restored workspace is hidden or still uses a lighting editor.");
            });
            check("Lighting areas in custom layouts migrate to available editors",view=>
            {
                var library=new XElement("workspaces",new XAttribute("format",2),new XAttribute("wheelPacks",1),new XAttribute("active","audit-custom"),new XElement("workspace",new XAttribute("id","audit-custom"),new XAttribute("name","Custom"),new XAttribute("role","custom"),MetadataWorkspaceLayout("lights","lightsXml")));
                view.RestoreWorkspaceLibrary(library);
                if(view.activeWorkspace.Name!="Custom"||!view.panes.Any(pane=>pane.Kind=="variations")||!view.panes.Any(pane=>pane.Kind=="variationsXml")||view.CaptureWorkspaceLibrary().Descendants("pane").Any(pane=>!ReleaseFeatures.EditorAvailable((string)pane.Attribute("kind"))))throw new InvalidDataException("Custom layout migration lost the workspace or kept obsolete editors.");
            });
            check("Legacy projects cannot restore disabled light markers or emission",view=>
            {
                var saved=new XElement("vehicleLights",new XAttribute("headlights",2),new XAttribute("position",true),new XAttribute("brake",true),new XAttribute("reverse",true),new XAttribute("left",true),new XAttribute("right",true),new XAttribute("coronas",true),new XAttribute("coronaCenters",true));
                var data=view.EnsureVehicleMetadata();if(data.Light==null)data.CreateLight(false);
                var lights=new XElement(data.Lights);var bones=view.vehicle.Bones.Count;
                // Write the same preview preferences that the experimental version stored.
                view.legacyVehicleLights=new XElement(saved);string file=Path.Combine(StudioPaths.Root,"legacy-light-markers.egvehicle");
                CompleteProjectCheck(async()=>{if(!await view.SaveProjectAsync(false,file))throw new InvalidDataException(view.status.Text);if(!await view.OpenProjectAsync(file,false))throw new InvalidDataException(view.status.Text);});
                var types=typeof(Viewer).Assembly.GetTypes();
                if(types.Any(type=>type.Name=="CoronaLayer"||type.Name=="CoronaSource"||type.Name=="CoronaOcclusion"||type.Name=="LiveLamp"))throw new InvalidDataException("Experimental lighting renderer remains in the release assembly.");
                if(view.workspaceLayouts.Any(item=>item.Role=="lights")||view.panes.Any(pane=>pane.Kind=="lights"||pane.Kind=="lightsXml")||view.scene.Children.OfType<System.Windows.Media.Media3D.Model3DGroup>().Any(group=>group.Children.OfType<System.Windows.Media.Media3D.SpotLight>().Any()))throw new InvalidDataException("An old project activated lighting editors or lamp sources.");
                if(view.vehicle.Bones.Count!=bones||!XNode.DeepEquals(lights,view.EnsureVehicleMetadata().Lights)||!XNode.DeepEquals(saved,view.legacyVehicleLights))throw new InvalidDataException("Suppressing the preview changed model bones, light metadata, or saved preferences.");
            });
            check("Corrupt wheel resources roll back a failed undo",view=>
            {
                view.wheelEdits.Add(new WheelRow{CategoryIndex=0,WheelName="corrupt_rim",WheelVariation="",ModShopLabel="AUDIT",RimRadius="0.4",Imported=true,OriginKey="corrupt-rim",SourceName="audit-fixture"});
                var before=view.CaptureEditState();var invalid=view.CaptureEditState();string file=Path.Combine(StudioPaths.Root,"corrupt-wheel-fixture.ydr");File.WriteAllText(file,"This is not a YDR resource.");
                invalid.Xml.Element("variations").Descendants("sirenSettings").First().SetAttributeValue("value",77);
                invalid.Xml.Element("wheelSettings").Add(new XElement("fit",new XAttribute("axle",1),new XAttribute("row",0),new XAttribute("modelName","corrupt_rim"),new XAttribute("asset",file)));
                bool rejected=false;try{CompleteProjectCheck(async()=>await view.ApplyEditState(invalid));}catch(Exception){rejected=true;}
                if(!rejected||!XNode.DeepEquals(before.Xml,view.CaptureEditState().Xml)||!view.IsEnabled)throw new InvalidDataException("Corrupt wheel failure did not restore the preceding metadata/wheel state.");
            });
            File.WriteAllLines(report,lines);return passed?0:1;
        }
    }
}
