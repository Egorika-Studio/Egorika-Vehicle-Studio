using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Media3D;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static string checkSourceModel;
        static void CheckInteractionChanges(Viewer view, Vehicle model, List<string> lines)
        {
            var seatingArchive=SeatingCheckArchive();if(seatingArchive!=null)CheckGameSeatLayouts(lines);
            if(Ui.Translate("de","Файл","File")!="Datei"||Ui.Translate("uk","Файл","File")!="Файл"||Ui.Translate("de","Рост (м)","Height (m)")!="Körpergröße (m)"||Ui.Translate("uk","Рост (м)","Height (m)")!="Зріст (м)")throw new InvalidDataException("Additional interface languages are unavailable.");
            var hidden=view.hidden.ToArray(); view.hidden.Clear();view.vehicle=model;var originalGeometry=model.Levels.Values.SelectMany(pieces=>pieces).Select(piece=>piece.Model.Geometry).ToArray();
            try
            {
                if(seatingArchive!=null)
                {
                view.characterArchive=seatingArchive;CheckLoadCharacter(view);if(view.CharacterSeats().Length==0||view.characterPreview==null||!view.scene.Children.Contains(view.characterPreview)||view.characterPose==null||view.characterPose.Tracks<10)throw new InvalidDataException("Game character did not attach to a source seat bone: "+view.characterStatus);
                if(!view.characterPose.HandIk||view.characterPose.HandError>0.08)throw new InvalidDataException("Driver wrist IK error: "+view.characterPose.HandError);
                var wheelScene=new Model3DGroup();wheelScene.Children.Add(view.characterPreview);foreach(var piece in model.Levels[(string)view.levels.SelectedItem].Where(p=>model.Bones[p.Bone].Name=="steeringwheel"))wheelScene.Children.Add(piece.Model);RenderGamePedInspection(new GamePedPose{Model=wheelScene},Path.Combine(StudioPaths.Root,"driver-wheel-ik.png"));
                var cached=view.characterPreview;view.UpdateCharacterPreview();if(view.characterPreview!=cached)throw new InvalidDataException("Unchanged character geometry was rebuilt.");
                var state=view.CaptureCharacter();state.SetAttributeValue("height",2.05);state.SetAttributeValue("forward",0.4);state.SetAttributeValue("up",0.35);view.RestoreCharacter(null);view.RestoreCharacter(state);CheckLoadCharacter(view);
                var fixedState=view.CaptureCharacter();if(fixedState.Attribute("height")!=null||fixedState.Attribute("forward")!=null||fixedState.Attribute("up")!=null||(string)fixedState.Attribute("ped")!=GamePedPose.PedName)throw new InvalidDataException("Legacy adjustable character settings survived the fixed MP preview.");
                state.Attributes().Where(attribute=>attribute.Name=="height"||attribute.Name=="forward"||attribute.Name=="up").Remove();
                if(!XNode.DeepEquals(state,view.CaptureCharacter())||!originalGeometry.SequenceEqual(model.Levels.Values.SelectMany(pieces=>pieces).Select(piece=>piece.Model.Geometry)))throw new InvalidDataException("Character settings did not round-trip or changed source geometry.");
                var placement=((MatrixTransform3D)view.characterPreview.Children[0].Transform).Matrix;var anchor=model.BonePosition(model.Bones.First(pair=>pair.Value.Name.Equals(view.characterSeat,StringComparison.OrdinalIgnoreCase)).Key,(string)view.levels.SelectedItem);
                if(Math.Abs(placement.Determinant-1)>0.0001||Math.Abs(placement.OffsetX-anchor.X)>0.0001||Math.Abs(placement.OffsetY-anchor.Y)>0.0001)throw new InvalidDataException("The fixed character was rescaled or offset from its seat.");
                if(VisualDescendants((DependencyObject)view.showCharacter.Parent).OfType<Slider>().Any())throw new InvalidDataException("Character adjustment sliders remain in the overlay.");
                view.RestoreCharacter(null);if(view.characterPreview!=null&&view.scene.Children.Contains(view.characterPreview))throw new InvalidDataException("Disabled character remains in the scene.");
                lines.Add("Seating: mp_m_freemode_01 streamed components/textures, native sit clip from vehicle layout, fixed game size, seat anchors, legacy offsets ignored, no adjustment sliders, cached geometry, unchanged vehicle meshes, removal when disabled; German/Ukrainian resources passed.");
                }
                else lines.Add("Native seating asset checks skipped: set SENTINEL_CHECK_CHARACTER_GAME to an installed GTA V folder. German/Ukrainian resources passed.");
            }finally{view.RestoreCharacter(null);foreach(int bone in hidden)view.hidden.Add(bone);}
            var data = new VehicleMetadata("sentinel5", null, null); data.AddVariationRow("plateProbabilities"); data.AddVariationRow("windowsWithExposedEdges");
            var blocks = view.VariationExtraBlocks(data);
            blocks.Measure(new Size(850, 450)); blocks.Arrange(new Rect(0, 0, 850, 450)); blocks.UpdateLayout();
            if (VisualDescendants(blocks).OfType<TextBox>().Count() < 3 || VisualDescendants(blocks).OfType<DataGrid>().Any()) throw new InvalidDataException("Additional carvariations parameters are not editable blocks.");
            var probability = data.Fields(false, "plateProbabilities").First(field => field.Node.Name == "Value"); probability.Value = "200";
            bool invalid = false; try { probability.Value = "-1"; } catch (ArgumentException) { invalid = true; }
            if (!invalid || probability.Value != "200") throw new InvalidDataException("Plate weight did not preserve unsigned integer semantics.");
            lines.Add("Interaction: plate/window blocks with probability validation passed.");
            CheckRelease311(checkSourceModel,lines);
            CheckVehiclePackExports(checkSourceModel, lines);
        }

        static void CheckVehiclePackExports(string modelPath, List<string> lines)
        {
            string stage = Path.Combine(StudioPaths.Root, "pack-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
            try
            {
                Func<string, int, VehiclePackItem> create = (name, id) =>
                {
                    string project = Path.Combine(stage, name + ".egvehicle");
                    using (var zip = ZipFile.Open(project, ZipArchiveMode.Create))
                    {
                        zip.CreateEntryFromFile(modelPath, "assets/" + name + ".yft");
                        using (var output = zip.CreateEntry("project.xml").Open()) new XElement("EgorikaVehicleProject", Attr("model", "assets/" + name + ".yft")).Save(output);
                    }
                    var item = new VehiclePackItem { Name = name, Project = project };
                    item.Meta["vehicles.meta"] = XDocument.Parse("<CVehicleModelInfo__InitDataList><InitDatas><Item><modelName>" + name + "</modelName><txdName>" + name + "</txdName><handlingId>SHARED</handlingId><layout>LAYOUT_SHARED</layout><future>keep</future></Item></InitDatas></CVehicleModelInfo__InitDataList>");
                    item.Meta["handling.meta"] = XDocument.Parse("<CHandlingDataMgr><HandlingData><Item type='CHandlingData'><handlingName>SHARED</handlingName><fMass value='1200'/></Item></HandlingData></CHandlingDataMgr>");
                    item.Meta["carvariations.meta"] = XDocument.Parse("<CVehicleModelInfoVariation><variationData><Item><modelName>" + name + "</modelName><lightSettings value='0'/></Item></variationData></CVehicleModelInfoVariation>");
                    item.Meta["carcols.meta"] = XDocument.Parse("<CVehicleModelInfoVarGlobal><Kits><Item><kitName>" + id + "_" + name + "_modkit</kitName><id value='" + id + "'/></Item></Kits><Lights><Item><id value='0'/><future value='17'/></Item></Lights></CVehicleModelInfoVarGlobal>");
                    item.Meta["vehiclelayouts.meta"] = XDocument.Parse("<CVehicleMetadataMgr><VehicleLayoutInfos><Item type='CVehicleLayoutInfo'><Name>LAYOUT_SHARED</Name></Item></VehicleLayoutInfos></CVehicleMetadataMgr>"); return item;
                };
                var items = new[] { create("sentinel5", 901), create("packtest", 902) };
                CheckVehiclePackValidation(items, stage, lines);
                string portable = modelPath.EndsWith("_hi.yft", StringComparison.OrdinalIgnoreCase) ? modelPath.Substring(0, modelPath.Length - 7) + ".yft" : modelPath;
                var model = new Vehicle(portable, null, Directory.GetFiles(Path.GetDirectoryName(modelPath), "*.ytd"));
                string dictionary = model.SavePortableTextures(Path.Combine(stage, "portable.ytd"), new string[0]);
                if (dictionary == null) throw new InvalidDataException("Portable texture dictionary was not created.");
                CheckPortableTextureCache(model, dictionary, lines);
                var offline = new Vehicle(portable, null, new[] { dictionary });
                if (offline.MissingTextures.Except(model.MissingTextures, StringComparer.OrdinalIgnoreCase).Any() || offline.TextureErrors.Count != 0 || offline.AppliedTextures == 0) throw new InvalidDataException("Portable model lost source textures without GTA.");
                var merged = VehiclePackExport.MergeMetadata(items);
                if (merged["vehicles.meta"].Descendants("modelName").Count() != 2 || merged["handling.meta"].Descendants("handlingName").Count() != 1 || merged["carcols.meta"].Root.Element("Kits").Elements().Count() != 2 || merged["carcols.meta"].Root.Element("Lights").Elements().Count() != 1 || merged["vehicles.meta"].Descendants("future").Count() != 2) throw new InvalidDataException("Pack merge lost vehicles, unknown fields or shared metadata.");
                bool rejected = false; items[1].Meta["handling.meta"].Descendants("fMass").Single().SetAttributeValue("value", "900");
                try { VehiclePackExport.MergeMetadata(items); } catch (InvalidDataException) { rejected = true; }
                if (!rejected) throw new InvalidDataException("Conflicting shared handling was silently overwritten.");
                items[1].Meta["handling.meta"].Descendants("fMass").Single().SetAttributeValue("value", "1200");
                items[1].Meta["carcols.meta"].Descendants("Kits").Single().Element("Item").Element("id").SetAttributeValue("value", "0901"); rejected = false;
                VehiclePackExport.Validate(items); var packWarnings = new List<MetadataIssue>(); VehiclePackExport.MergeMetadata(items, packWarnings);
                if (!packWarnings.Any(issue => issue.Location.Contains("Kits/id")) || packWarnings.Any(issue => issue.Error)) throw new InvalidDataException("Conflicting pack kit IDs did not become nonblocking warnings.");
                items[1].Meta["carcols.meta"].Descendants("Kits").Single().Element("Item").Element("id").SetAttributeValue("value", "902");
                var scoped = VehiclePackMetadata.Scope(merged["vehicles.meta"], "PACKTEST", "vehicles.meta");
                if (scoped.Descendants("modelName").Single().Value != "packtest") throw new InvalidDataException("Vehicle metadata scoping is not case insensitive.");
                var relationships = new XElement("txdRelationships", new XElement("Item", new XElement("child", "packtest"), new XElement("parent", "shared_parent")), new XElement("Item", new XElement("child", "shared_parent"), new XElement("parent", "vehshare")), new XElement("Item", new XElement("child", "unrelated"), new XElement("parent", "other")));
                scoped.Root.Add(relationships);
                if (VehiclePackMetadata.Scope(scoped, "packtest", "vehicles.meta").Root.Element("txdRelationships").Elements("Item").Count() != 2) throw new InvalidDataException("Vehicle scoping lost a texture-parent chain or retained unrelated relationships.");
                items[1].Meta["handling.meta"].Descendants("fMass").Single().SetAttributeValue("value", "900");
                items[1].Meta["carcols.meta"].Descendants("Kits").Single().Element("Item").Element("id").SetAttributeValue("value", "901");
                packWarnings.Clear(); string five = Path.Combine(stage, "fivem"); VehiclePackExport.FiveM(five, "pack_test", items, packWarnings);
                if (packWarnings.Count < 2 || packWarnings.Any(issue => issue.Error) || XDocument.Load(Path.Combine(five, "data", "handling.meta")).Descendants("fMass").Count() != 2) throw new InvalidDataException("FiveM metadata conflicts blocked export or lost conflicting definitions.");
                if (Directory.GetFiles(Path.Combine(five, "stream"), "*.yft").Length != 2 || XDocument.Load(Path.Combine(five,"data","carvariations.meta")).Descendants("modelName").Count() != 2 || !File.ReadAllText(Path.Combine(five,"fxmanifest.lua")).Contains("VEHICLE_LAYOUTS_FILE")) throw new InvalidDataException("FiveM pack omitted merged definitions, assets or registrations.");
                items[1].Meta["handling.meta"].Descendants("fMass").Single().SetAttributeValue("value", "1200");
                items[1].Meta["carcols.meta"].Descendants("Kits").Single().Element("Item").Element("id").SetAttributeValue("value", "902");
                string rpf = Path.Combine(stage, "dlc.rpf"); VehiclePackExport.Rpf(rpf, "pack_test", items);
                var archive = GameTextures.OpenRpf(rpf); var models = archive.Models().ToArray();
                if (models.Length != 2 || archive.ReadModel("packtest").Fragment == null || archive.VehiclePackMeta("packtest")["handling.meta"].Descendants("handlingName").Single().Value != "SHARED") throw new InvalidDataException("Exported RPF cannot reopen its models/metadata.");
                lines.Add("Vehicle pack: two independent projects merged to FiveM and nested dlc.rpf, reopened actual YFT resources, shared handling/layout/light deduplicated, unknown fields retained; conflicting handling and kit IDs exported with warnings and without discarding definitions; portable YTD reloaded without GTA or source dictionaries.");
            }
            finally
            {
                string root = Path.GetFullPath(StudioPaths.Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!Path.GetFullPath(stage).StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe check directory.");
                Directory.Delete(stage, true);
            }
        }

        static void CheckPortableTextureCache(Vehicle model, string cache, List<string> lines)
        {
            foreach (var broken in new[] { new byte[0], new byte[] { 1, 2, 3 } })
            {
                File.WriteAllBytes(cache, broken);
                if (model.SavePortableTextures(cache, new[] { cache }) != cache || new FileInfo(cache).Length < 16)
                    throw new InvalidDataException("Interrupted portable cache was not rebuilt.");
                var check = new CodeWalker.GameFiles.YtdFile(); check.Load(File.ReadAllBytes(cache));
                if (check.TextureDict == null) throw new InvalidDataException("Rebuilt portable cache is not a YTD.");
            }
            byte[] valid = File.ReadAllBytes(cache);
            string originalFolder = Path.Combine(Path.GetDirectoryName(cache), "original"); Directory.CreateDirectory(originalFolder);
            string original = Path.Combine(originalFolder, Path.GetFileName(cache)); File.WriteAllBytes(original, new byte[0]);
            bool rejected = false;
            try { model.SavePortableTextures(cache, new[] { original }); } catch (ArgumentException) { rejected = true; }
            if (!rejected || !valid.SequenceEqual(File.ReadAllBytes(cache)) || new FileInfo(original).Length != 0)
                throw new InvalidDataException("An invalid original YTD was silently discarded or modified.");
            File.WriteAllText(cache + ".bak", "retained backup"); rejected = false;
            using (var locked = new FileStream(cache, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { model.SavePortableTextures(cache, new[] { cache }); } catch (IOException) { rejected = true; }
            if (!rejected || !valid.SequenceEqual(File.ReadAllBytes(cache)) || File.ReadAllText(cache + ".bak") != "retained backup" || Directory.GetFiles(Path.GetDirectoryName(cache), "*.tmp").Length != 0)
                throw new InvalidDataException("Failed portable cache commit lost the old resource/backup or left a temporary file.");
            lines.Add("PASS portable texture cache: zero/truncated generated YTD rebuilt, original YTD errors retained, failed atomic replacement preserves cache and backup and cleans temporary files.");
        }
    }
}
