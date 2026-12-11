using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class WorkspacePreset
        {
            internal string Id, Name;
            internal string[] Editors;
            internal Func<XElement> Create;
        }

        // Register future built-in workspaces here; no version-specific restore branch is needed.
        static readonly WorkspacePreset[] BuiltInWorkspacePresets =
        {
            new WorkspacePreset { Id="carcols", Name="Carcols", Editors=new[]{"tuning"}, Create=()=>MetadataWorkspaceLayout("tuning","xml") },
            new WorkspacePreset { Id="carvariations", Name="Carvariations", Editors=new[]{"variations"}, Create=()=>MetadataWorkspaceLayout("variations","variationsXml") },
            new WorkspacePreset { Id="wheelPacks", Name="Wheel packs", Editors=new[]{"wheelEditor"}, Create=WheelPackWorkspaceLayout },
        };

        readonly HashSet<string> workspacePresetHistory = new HashSet<string>(StringComparer.Ordinal);
        const int WorkspacePresetHistoryLimit = 1024;
        static bool ValidWorkspacePresetId(string id) { return id != null && Regex.IsMatch(id, @"\A[A-Za-z][A-Za-z0-9._-]{0,63}\z"); }

        static HashSet<string> ReadWorkspacePresetHistory(XElement xml)
        {
            // Read legacy flags even when the new tracker exists, before any live layout changes.
            bool wheelsKnown = (int?)xml.Attribute("wheelPacks") == 1;
            var history = new HashSet<string>(StringComparer.Ordinal);
            var records = xml.Elements("workspacePresets").ToArray();
            if (records.Length > 1) throw new InvalidDataException("Duplicate workspace preset history.");
            if (records.Length == 1)
            {
                var record = records[0];
                if ((int?)record.Attribute("version") != 1 || record.Elements().Count() > WorkspacePresetHistoryLimit)
                    throw new InvalidDataException("Unsupported workspace preset history.");
                foreach (var seen in record.Elements())
                {
                    string id = (string)seen.Attribute("id");
                    if (seen.Name != "seen" || !ValidWorkspacePresetId(id) || !history.Add(id))
                        throw new InvalidDataException("Invalid or duplicate workspace preset identifier.");
                }
            }
            else if ((int?)xml.Attribute("format") == 2)
            {
                // These two presets predate format 2; their absence may be deliberate.
                history.UnionWith(new[] { "carcols", "carvariations" });
                if (wheelsKnown) history.Add("wheelPacks");
            }
            return history;
        }

        static WorkspaceLayout EnsureWorkspacePreset(List<WorkspaceLayout> items, WorkspacePreset preset)
        {
            var existing = items.FirstOrDefault(item => item.Role == preset.Id);
            if (existing != null) return existing;
            existing = items.FirstOrDefault(item => String.IsNullOrEmpty(item.Role) && item.Layout != null && item.Layout.Elements("pane").Any(pane => preset.Editors.Contains((string)pane.Attribute("kind"))));
            if (existing != null) { existing.Role = preset.Id; return existing; }
            if (items.Count >= 32) return null;
            var layout = preset.Create(); ValidateWorkspaceLayout(layout);
            string name = preset.Name; int suffix = 2;
            while (items.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = preset.Name + " " + suffix++;
            var created = new WorkspaceLayout { Id=Guid.NewGuid().ToString("N"), Name=name, Role=preset.Id, Layout=layout };
            items.Add(created); return created;
        }

        static void UpgradeWorkspacePresets(List<WorkspaceLayout> items, HashSet<string> known, WorkspacePreset[] catalog)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var preset in catalog)
                if (!ValidWorkspacePresetId(preset.Id) || !ids.Add(preset.Id) || String.IsNullOrWhiteSpace(preset.Name) || preset.Name.Length > 32 || preset.Name.Any(Char.IsControl) || preset.Editors == null || preset.Create == null)
                    throw new InvalidDataException("Invalid built-in workspace catalog.");
            foreach (var preset in catalog)
            {
                if (items.Any(item => item.Role == preset.Id)) { known.Add(preset.Id); continue; }
                if (known.Contains(preset.Id)) continue;
                // At the tab limit leave the preset unseen so a later startup can retry it.
                if (EnsureWorkspacePreset(items, preset) != null) known.Add(preset.Id);
            }
            if (known.Count > WorkspacePresetHistoryLimit) throw new InvalidDataException("Workspace preset history is too large.");
        }

        void AddWorkspacePreset(string id)
        {
            var preset = BuiltInWorkspacePresets.Single(item => item.Id == id);
            if (EnsureWorkspacePreset(workspaceLayouts, preset) != null) workspacePresetHistory.Add(id);
        }

        XElement CaptureWorkspacePresetHistory()
        {
            return new XElement("workspacePresets", new XAttribute("version", 1), workspacePresetHistory.OrderBy(id => id, StringComparer.Ordinal).Select(id => new XElement("seen", new XAttribute("id", id))));
        }
    }
}
