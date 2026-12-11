using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    // Archive identity is explicit: browsing never changes selectedModel or uses its DLC priority.
    sealed class GameMetadataFile
    {
        internal RpfFileEntry Entry;
        internal bool OriginalGame;
        public string Kind { get; internal set; }
        public string Source { get; internal set; }
        public override string ToString() { return Source; }
    }

    sealed class GameMetadataRecord
    {
        internal string Section;
        internal int Index;
        public string Name { get; internal set; }
        public override string ToString() { return Name; }
    }

    static class GameMetadataSelection
    {
        internal static GameMetadataRecord[] Records(XDocument document, string kind)
        {
            if (document == null || document.Root == null) throw new InvalidDataException("Empty metadata document.");
            string[] sections;
            switch (kind)
            {
                case "carcols.meta": sections = new[] { "Kits", "Wheels" }; break;
                case "carvariations.meta": sections = new[] { "variationData" }; break;
                case "handling.meta": sections = new[] { "HandlingData" }; break;
                case "vehicles.meta": sections = new[] { "InitDatas" }; break;
                default: sections = document.Root.Elements().Select(node => node.Name.LocalName).Distinct().ToArray(); break;
            }
            var records = new List<GameMetadataRecord>();
            foreach (string section in sections)
            {
                var list = document.Root.Element(section); if (list == null) continue;
                int index = 0;
                foreach (var item in list.Elements("Item"))
                {
                    string name = new[] { "modelName", "kitName", "handlingName", "Name", "name" }.Select(key => (string)item.Element(key)).FirstOrDefault(value => !String.IsNullOrWhiteSpace(value));
                    if (name == null) name = section + " #" + (index + 1);
                    records.Add(new GameMetadataRecord { Section = section, Index = index++, Name = name });
                }
            }
            return records.ToArray();
        }

        internal static XElement Entry(XDocument document, GameMetadataRecord record)
        {
            var section = document.Root.Element(record.Section);
            var item = section == null ? null : section.Elements("Item").ElementAtOrDefault(record.Index);
            if (item == null) throw new InvalidDataException("The selected metadata record is unavailable.");
            return item;
        }

        internal static XDocument Export(XDocument document, string kind, GameMetadataRecord record)
        {
            if (record == null) return new XDocument(document);
            var entry = Entry(document, record);
            if (kind == "vehicles.meta") return VehiclePackMetadata.Scope(document, (string)entry.Element("modelName"), kind);
            if (kind == "vehiclelayouts.meta" && record.Section == "VehicleLayoutInfos")
                return VehiclePackMetadata.Scope(document, null, kind, null, (string)entry.Element("Name"));
            // Layout fragments and positional wheel categories require the whole file.
            if (kind == "vehiclelayouts.meta" || record.Section == "Wheels") return new XDocument(document);
            var copy = new XDocument(document);
            copy.Root.Element(record.Section).Elements("Item").Where((item, index) => index != record.Index).Remove();
            return copy;
        }

        internal static bool Editable(string kind, GameMetadataRecord record)
        {
            return record != null && (kind == "carcols.meta" && record.Section == "Kits" || kind == "carvariations.meta" && record.Section == "variationData");
        }

        internal static XDocument CopyVariation(VehicleMetadata target, XElement donor)
        {
            if (donor.Element("modelName") == null) throw new InvalidDataException("Missing modelName.");
            var document = new XDocument(target.Variations); var entry = new XElement(donor);
            entry.Element("modelName").Value = target.Model;
            document.Root.Element("variationData").Elements("Item").First(item => String.Equals((string)item.Element("modelName"), target.Model, StringComparison.OrdinalIgnoreCase)).ReplaceWith(entry);
            // Normalize only this model's required fields; unrelated entries remain intact.
            return new VehicleMetadata(target.Model, document, target.Lights).Variations;
        }

    }

    sealed partial class GameTextures
    {
        GameMetadataSearchIndex metadataSearch;
        internal GameMetadataSearchIndex MetadataSearchIndex()
        {
            if(metadataSearch==null)metadataSearch=new GameMetadataSearchIndex(MetadataFiles(),ReadMetadataFile);
            return metadataSearch;
        }

        internal GameMetadataFile[] MetadataFiles()
        {
            return metadata.Distinct().Where(entry => VehiclePackExport.Types.ContainsKey(Path.GetFileNameWithoutExtension(entry.Name) + ".meta"))
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new GameMetadataFile { Entry = entry, Kind = Path.GetFileNameWithoutExtension(entry.Name).ToLowerInvariant() + ".meta", Source = entry.Path, OriginalGame = IsInstalledGame }).ToArray();
        }

        internal XDocument ReadMetadataFile(GameMetadataFile file)
        {
            if (file == null || !metadata.Contains(file.Entry)) throw new InvalidDataException("Unknown metadata source.");
            string xml = DecodeMetadata(file.Entry, Path.GetFileNameWithoutExtension(file.Kind));
            if (String.IsNullOrWhiteSpace(xml)) throw new InvalidDataException("Empty metadata source: " + file.Source);
            if (xml.Length > ProjectArchive.XmlLimit) throw new InvalidDataException("Metadata source exceeds the XML size limit.");
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
            {
                var document = new XDocument(ProjectArchive.ReadXml(stream, ProjectArchive.XmlLimit));
                if (IsInstalledGame) MetadataImport.RegisterGameDocument(document, file.Source);
                return document;
            }
        }
    }

    sealed partial class Viewer
    {
        GameMetadataBrowser gameMetadataBrowser;
        internal bool CanImportGameMetadata { get { return vehicle!=null&&!loading&&!switchingSource; } }
        internal event Action MetadataImportTargetChanged { add { AreaStateChanged+=value; } remove { AreaStateChanged-=value; } }
        async void OpenGameMetadata(string initialKind = null)
        {
            try
            {
                if (gameMetadataBrowser != null) { gameMetadataBrowser.Activate(); return; }
                if (loading || !await EnsureArchives()) return;
                // Another invocation may have completed while archive initialization was awaiting.
                if (gameMetadataBrowser != null) { gameMetadataBrowser.Activate(); return; }
                gameMetadataBrowser = new GameMetadataBrowser(this, gameTextures, initialKind);
                gameMetadataBrowser.Closed += (s, e) => gameMetadataBrowser = null;
                gameMetadataBrowser.Show();
            }
            catch (Exception ex) { gameMetadataBrowser = null; status.Text = ex.Message; }
        }

        internal bool ApplyGameMetadata(GameMetadataFile file, XDocument document, GameMetadataRecord record, bool confirm = true)
        {
            if (loading || switchingSource || !GameMetadataSelection.Editable(file.Kind, record) || !CommitMetadataEdits()) return false;
            if (!ReadyEditor())
            { status.Text = Ui.Text("Откройте автомобиль для загрузки данных в редактор. Просмотр и сохранение копии доступны без автомобиля.", "Open a vehicle to load data into the editor. Browsing and saving a copy are available without a vehicle."); return false; }
            var donor = new XElement(GameMetadataSelection.Entry(document, record));
            // Construct and validate replacements before asking to replace live editor data.
            var variation = file.Kind == "carvariations.meta" ? GameMetadataSelection.CopyVariation(EnsureVehicleMetadata(), donor) : null;
            if (confirm && MessageBox.Show((Window)gameMetadataBrowser ?? this,
                Ui.Text("Заменить данные текущего редактора выбранной записью? 3D-модель не изменится. Для carvariations идентификатор текущей записи сохраняется.", "Replace the current editor data with this record? The 3D model stays unchanged. Carvariations retains the current record's identifier.") + "\n\n" + record.Name + "\n" + file.Source,
                Ui.Text("Данные meta из GTA V", "Metadata from GTA V"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
            EnsureEditBaseline(); RecordEditHistory();
            if (variation != null)
            {
                var data = EnsureVehicleMetadata(); data.Variations = variation; loadedVariations = new XDocument(variation);
                MetadataEdited(true); UpdateSpawnColors(data.Variation);
            }
            else
            {
                // Keep a private immutable source copy so existing project/undo asset paths remain valid.
                string folder = Path.Combine(StudioPaths.Setting("game-meta"), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "carcols.meta");
                using (var output = File.Create(path)) TuningEditor.WriteCarcols(GameMetadataSelection.Export(document, file.Kind, record), output);
                if (file.OriginalGame)
                    MetadataImport.RegisterGameDocument(GameMetadataSelection.Export(document, file.Kind, record), file.Source);
                tuningEditor.LoadCarcols(path, false, (string)donor.Element("kitName"));
                foreach (var choice in tuningChoices.Values.ToArray()) SetTuningCheck(choice.Part, false);
                tuningChoices.Clear(); isolatedTuning = null; UpdateTuningTree(); RefreshScene();
            }
            RecordEditHistory(); UpdateAreaCopies(); RefreshCarcolsPreview();
            status.Text = Ui.Text("Данные загружены из игры: ", "Loaded game metadata: ") + record.Name + " · " + file.Source;
            return true;
        }
    }

}
