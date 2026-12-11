using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        bool projectSwitching;
        // Test seam also exercises failures after scene installation, not only bad manifest parsing.
        internal Action<string> ProjectOpenCheckpoint;
        static void ValidateProjectState(XElement root)
        {
            // Never open and later overwrite project state owned by an unavailable extension.
            var supported = new HashSet<string>(("metadataProfile lod render time xray grid axes viewportInfo statistics origin sky hoverOutline axisMask gridScale gridExtent reflections environment ao children projection yaw pitch distance free flyYaw flyPitch flyX flyY flyZ unbound panX panY panZ game rpf versionPath package livery plate character sourceScope wheelSettings stance vehicleLights colors hidden enabled layout workspaces editor comparisonVariations sessionProject model high variations manualLivery plateImage wheelModel wheelTextures wheelAssets textures partAssets support characterAssets").Split(' '), StringComparer.Ordinal);
            if(root.Name!="EgorikaVehicleProject")throw new InvalidDataException("Invalid project manifest.");
            var unsupported=root.Elements().FirstOrDefault(node=>node.Name.NamespaceName.Length!=0||!supported.Contains(node.Name.LocalName));
            if(unsupported!=null)throw new InvalidDataException(Ui.Text("Проект содержит данные недоступного расширения. Откройте оригинал в сборке с этим расширением: ","This project contains data for an unavailable extension. Open the original in a build that supports it: ")+unsupported.Name);
            foreach(var color in root.Elements("colors").Elements("color")){int layer=(int)color.Attribute("layer");}
            foreach(var bone in root.Elements("hidden").Elements("bone")){int tag=(int)bone;}
            foreach(var part in root.Elements("enabled").Elements("part")){int index=(int)part;}
            foreach(var node in root.Elements("comparisonVariations").Concat(root.Elements("editor").Elements("comparisonSource")))if((bool?)node.Attribute("empty")!=true)ProjectArchive.ReadBaseline(node);
            var editor=root.Element("editor");if(editor!=null){if(editor.Element("CVehicleModelInfoVarGlobal")==null)throw new InvalidDataException("Missing project carcols data.");bool flag=(bool?)editor.Attribute("exportVariations")??false;}
            var scope=root.Element("sourceScope");if(scope!=null){bool game=(bool?)scope.Attribute("game")??false;}
            var workspaces=root.Element("workspaces");if(workspaces!=null)ValidateProjectWorkspaces(workspaces);
            else if(root.Element("layout")!=null&&(int?)root.Element("layout").Attribute("format")==2)ValidateWorkspaceLayout(new XElement(root.Element("layout")));
            var wheels=root.Element("wheelSettings");if(wheels!=null)
            {
                int axle=(int?)wheels.Attribute("axle")??0;bool variation=(bool?)wheels.Attribute("variation")??false;
                foreach(var row in wheels.Elements("row")){foreach(string name in new[]{"category","order"}){int number=(int?)row.Attribute(name)??0;}foreach(string name in new[]{"active","imported"}){bool flag=(bool?)row.Attribute(name)??false;}if(row.Element("Item")==null)throw new InvalidDataException("Missing wheel row.");}
                foreach(var fit in wheels.Elements("fit")){int row=(int?)fit.Attribute("row")??-1,axleFit=(int?)fit.Attribute("axle")??0;if(row<0||row>=wheels.Elements("row").Count()||axleFit<1||axleFit>2)throw new InvalidDataException("Invalid wheel axle setting.");}
            }
        }
        static void ValidateProjectWorkspaces(XElement xml)
        {
            if((int?)xml.Attribute("format")!=1&&(int?)xml.Attribute("format")!=2)throw new InvalidDataException("Invalid workspaces file.");
            ReadWorkspacePresetHistory(xml);
            var items=xml.Elements("workspace").ToArray();var ids=new HashSet<string>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(items.Length<1||items.Length>32)throw new InvalidDataException("Invalid workspace count.");
            foreach(var item in items){string id=(string)item.Attribute("id"),name=(string)item.Attribute("name");if(String.IsNullOrWhiteSpace(id)||id.Length>64||!ids.Add(id)||String.IsNullOrWhiteSpace(name)||name.Length>40||name.Any(Char.IsControl)||!names.Add(name))throw new InvalidDataException("Invalid or duplicate workspace.");ValidateWorkspaceLayout(item.Element("layout")==null?null:new XElement(item.Element("layout")));}
            if(!ids.Contains((string)xml.Attribute("active")))throw new InvalidDataException("Invalid active workspace.");
        }
        static Action Keep<T>(ICollection<T> collection){var values=collection.ToArray();return ()=>{collection.Clear();foreach(var value in values)collection.Add(value);};}
        static Action Keep<K,V>(IDictionary<K,V> dictionary){var values=dictionary.ToArray();return ()=>{dictionary.Clear();foreach(var value in values)dictionary.Add(value.Key,value.Value);};}
        Action KeepProjectWheels()
        {
            var restore=new[]{Keep(wheelEdits),Keep(extraWheelArchives),Keep(pendingWheelArchives),Keep(wheelDocuments),Keep(bundledWheelAssets),Keep(wheelAssetLocations),Keep(wheelPreviewAssets),Keep(wheelFits),Keep(wheelModelPool),Keep(wheelSlotOrigins),Keep(wheelTextureFolders)};
            var library=wheelLibrary;var snapshot=wheelCatalogSnapshot;var selection=wheelEditorSelection;var active=activeWheel;var file=wheelFile;var name=fittedWheelName;var textures=wheelTextures;var meshes=wheelMeshes;int axle=wheelAxle;bool variation=wheelVariation,needsGame=wheelRestoreNeedsGame,complete=wheelSnapshotComplete;string scope=wheelPreviewScope;
            return ()=>{foreach(var action in restore)action();wheelLibrary=library;wheelCatalogSnapshot=snapshot;wheelEditorSelection=selection;activeWheel=active;wheelFile=file;fittedWheelName=name;wheelTextures=textures;wheelMeshes=meshes;wheelAxle=axle;wheelVariation=variation;wheelRestoreNeedsGame=needsGame;wheelSnapshotComplete=complete;wheelPreviewScope=scope;wheelMetaRevision++;wheelCatalogRevision++;wheelReplacementContext=-1;};
        }
        // Retains the old editor and live resources until commit. Rollback never reloads old YFTs.
        sealed class ProjectSwitch
        {
            internal Action Rollback,Commit;
        }
        ProjectSwitch BeginProjectSwitch()
        {
            var oldVehicle=vehicle;var oldEditor=tuningEditor;var oldEditorContent=editorSlot.Content;
            var pendingParent=pendingTuning.Parent as Panel;var assignedParent=tuningTree.Parent as Panel;
            var assignedContent=tuningTree.Parent as ContentControl;var oldTuningScroll=tuningTableScroll;var oldRowsEditor=tuningRowsEditor;
            double oldTuningOffset=oldTuningScroll==null?0:oldTuningScroll.VerticalOffset;
            var restoreRows=Keep(tuningRowNodes);var restoreRowSignatures=Keep(tuningRowSignatures);var restoreHoverRows=Keep(hoverTuningCache);
            FrameworkElement oldTuningHeader;areaHeaderTools.TryGetValue(editorSlot,out oldTuningHeader);
            int pendingIndex=pendingParent==null?-1:pendingParent.Children.IndexOf(pendingTuning),assignedIndex=assignedParent==null?-1:assignedParent.Children.IndexOf(tuningTree);
            var oldNormal=currentNormal;var oldHigh=currentHigh;var oldDictionaries=currentDictionaries;var oldPath=projectPath;var oldTitle=Title;var oldSource=sourceArchives;var oldGame=gameTextures;var oldGameFolder=gameFolder;var oldPackage=packageFolder;var oldCarcols=autoCarcols;var oldVariations=projectVariations;var oldParts=projectParts;var oldScope=sourceScope;bool oldFiveM=metadataFiveM;
            var oldMetadata=vehicleMetadata;var oldMetadataVehicle=metadataVehicle;var oldLoaded=loadedVariations;
            var oldSteps=editSteps.ToArray();int oldCursor=editCursor;var oldBaseline=editBaseline;var oldTyping=historyTyping;var oldHistoryTime=historyTime;
            var restoreTuningChecks=Keep(tuningChecks);var oldTuningNodes=tuningTree.Items.Cast<object>().ToArray();var oldPending=pendingTuning.ItemsSource;var oldPendingSelection=pendingTuning.SelectedItem;var oldTuningSelection=selectedTuningPart;
            var restoreWheels=KeepProjectWheels();var restoreChoices=Keep(tuningChoices);var restoreHidden=Keep(hidden);var restoreControls=Keep(controls);var restoreParents=Keep(boneParents);var restoreFinishes=Keep(paintFinishes);
            var oldNodes=tree.Items.Cast<object>().ToArray();var oldLevels=levels.Items.Cast<object>().ToArray();var oldLevel=levels.SelectedItem;var oldLiveries=liveries.ItemsSource;var oldLivery=liveries.SelectedItem;var oldSpawn=spawnColors.ItemsSource;var oldSpawnItem=spawnColors.SelectedItem;
            var paints=paintFields.ToDictionary(pair=>pair.Key,pair=>pair.Value.Text);var checks=new[]{xray,showFloorGrid,showSceneAxes,showViewportInfo,showStatistics,showOrigin,showSky,showHoverOutline,aoEnabled,hideChildren,projection,freeCamera}.Concat(visibleAxes).ToDictionary(box=>box,box=>box.IsChecked);
            var sliders=new[]{clock,reflect,gridScale,gridExtent}.ToDictionary(slider=>slider,slider=>slider.Value);int oldRender=renderMode.SelectedIndex,oldEnvironment=environmentChoice.SelectedIndex;
            var oldPlate=selectedPlateStyle;var oldPlateText=plateText;var oldPlatePath=customPlatePath;var oldPlateImage=customPlateImage;var oldManual=manualLiveryPath;var oldStance=CaptureStanceSettings();var oldLights=legacyVehicleLights;
            var oldCharacter=CaptureCharacter();var oldCharacterAssets=projectCharacterAssets;var oldPoses=Keep(characterPoses);var oldCharacterDefinitions=Keep(characterSavedDefinitions);
            double oldYaw=yaw,oldPitch=pitch,oldDistance=distance,oldFlyYaw=flyYaw,oldFlyPitch=flyPitch,oldPreviousDistance=previousDistance,oldIsolatedRadius=isolatedRadius;var oldFreePosition=freePosition;var oldPan=orbitPan;var oldIsolatedBone=isolatedBone;var oldIsolatedTuning=isolatedTuning;var oldIsolatedCenter=isolatedCenter;string oldPreviousLod=previousLod;bool oldUnbound=hideUnboundGeometry;
            var oldLayout=CaptureWorkspaceLibrary();
            if(hoverTuningDelay!=null)hoverTuningDelay.Stop();
            if(pendingParent!=null)pendingParent.Children.Remove(pendingTuning);if(assignedParent!=null)assignedParent.Children.Remove(tuningTree);if(assignedContent!=null&&assignedContent.Content==tuningTree)assignedContent.Content=null;editorSlot.Content=null;tuningEditor=null;
            return new ProjectSwitch
            {
                Commit=()=>{if(oldEditor!=null){discardTuningEditor=true;try{oldEditor.Close();}finally{discardTuningEditor=false;}}},
                Rollback=()=>
                {
                    CloseTuningEditor();vehicle=oldVehicle;tuningEditor=oldEditor;editorSlot.Content=oldEditorContent;
                    if(pendingParent!=null)pendingParent.Children.Insert(Math.Min(pendingIndex,pendingParent.Children.Count),pendingTuning);if(assignedParent!=null)assignedParent.Children.Insert(Math.Min(assignedIndex,assignedParent.Children.Count),tuningTree);
                    if(assignedContent!=null)assignedContent.Content=tuningTree;tuningTableScroll=oldTuningScroll;tuningRowsEditor=oldRowsEditor;restoreRows();restoreRowSignatures();restoreHoverRows();if(oldTuningScroll!=null)ForwardNestedWheel(tuningTree,oldTuningScroll);
                    if(oldTuningHeader!=null)areaHeaderTools[editorSlot]=oldTuningHeader;else areaHeaderTools.Remove(editorSlot);
                    currentNormal=oldNormal;currentHigh=oldHigh;currentDictionaries=oldDictionaries;projectPath=oldPath;Title=oldTitle;sourceArchives=oldSource;gameTextures=oldGame;gameFolder=oldGameFolder;packageFolder=oldPackage;autoCarcols=oldCarcols;projectVariations=oldVariations;projectParts=oldParts;sourceScope=oldScope;metadataFiveM=oldFiveM;
                    vehicleMetadata=oldMetadata;metadataVehicle=oldMetadataVehicle;loadedVariations=oldLoaded;metadataRevision++;metadataStructure++;metadataSyncedRevision=-1;metadataSyncedEditor=null;
                    restoreWheels();restoreChoices();restoreTuningChecks();tuningTree.Items.Clear();foreach(var node in oldTuningNodes)tuningTree.Items.Add(node);pendingTuning.ItemsSource=oldPending;pendingTuning.SelectedItem=oldPendingSelection;selectedTuningPart=oldTuningSelection;foreach(var choice in tuningChoices.Values)SetTuningCheck(choice.Part,choice.Enabled);restoreHidden();restoreControls();restoreParents();restoreFinishes();wireMeshes.Clear();stanceTransforms.Clear();stanceWheelBounds.Clear();stanceLevel=null;
                    tree.Items.Clear();foreach(var node in oldNodes)tree.Items.Add(node);levels.Items.Clear();foreach(var level in oldLevels)levels.Items.Add(level);levels.SelectedItem=oldLevel;liveries.ItemsSource=oldLiveries;liveries.SelectedItem=oldLivery;spawnColors.ItemsSource=oldSpawn;spawnColors.SelectedItem=oldSpawnItem;
                    foreach(var pair in paints)paintFields[pair.Key].Text=pair.Value;foreach(var pair in checks)pair.Key.IsChecked=pair.Value;foreach(var pair in sliders)pair.Key.Value=pair.Value;renderMode.SelectedIndex=oldRender;environmentChoice.SelectedIndex=oldEnvironment;
                    selectedPlateStyle=oldPlate;plateText=oldPlateText;customPlatePath=oldPlatePath;customPlateImage=oldPlateImage;manualLiveryPath=oldManual;legacyVehicleLights=oldLights;RestoreStanceSettings(oldStance);
                    projectCharacterAssets=oldCharacterAssets;oldPoses();oldCharacterDefinitions();RestoreCharacter(oldCharacter);
                    if(!XNode.DeepEquals(oldLayout,CaptureWorkspaceLibrary()))RestoreWorkspaceLibrary(oldLayout);
                    yaw=oldYaw;pitch=oldPitch;distance=oldDistance;flyYaw=oldFlyYaw;flyPitch=oldFlyPitch;freePosition=oldFreePosition;orbitPan=oldPan;isolatedBone=oldIsolatedBone;isolatedTuning=oldIsolatedTuning;isolatedCenter=oldIsolatedCenter;isolatedRadius=oldIsolatedRadius;previousLod=oldPreviousLod;previousDistance=oldPreviousDistance;hideUnboundGeometry=oldUnbound;
                    editSteps.Clear();editSteps.AddRange(oldSteps);editCursor=oldCursor;editBaseline=oldBaseline;historyTyping=oldTyping;historyTime=oldHistoryTime;
                    UpdateSourceControls();UpdateEnvironment();MoveCamera();RefreshScene();RefreshCarcolsPreview();UpdateAreaCopies();
                    if(oldTuningScroll!=null)Dispatcher.BeginInvoke(new Action(()=>{if(tuningTableScroll==oldTuningScroll)oldTuningScroll.ScrollToVerticalOffset(oldTuningOffset);}),System.Windows.Threading.DispatcherPriority.Loaded);
                }
            };
        }
    }
}
