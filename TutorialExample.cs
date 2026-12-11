using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace SentinelViewer
{
    sealed partial class GameTextures
    {
        // Explicit developer preparation only. Runtime lessons never invoke this game scan.
        internal static void PrepareTutorialExample(string gameFolder, string destination)
        {
            string output = Path.GetFullPath(destination); Directory.CreateDirectory(Path.GetDirectoryName(output));
            string scratch = Path.Combine(Path.GetTempPath(), "EgorikaTutorial-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(scratch);
            string temporary = Path.Combine(Path.GetDirectoryName(output), "comet6-" + Guid.NewGuid().ToString("N") + ".rpf");
            try
            {
                var source = new GameTextures(gameFolder);
                var version = source.Models().First(m => String.Equals(m.Name, "comet6", StringComparison.OrdinalIgnoreCase));
                source.ExportPreview(version, scratch);
                foreach (string name in source.versions.Keys.Where(n => n.StartsWith("comet6", StringComparison.OrdinalIgnoreCase)).ToArray())
                {
                    var entry = source.Preferred(name, version.Entry); if (entry != null) WriteResource(entry, scratch);
                }
                // Generic vehicle maps already ship in assets/shared. Do not duplicate the whole game's
                // shared dictionaries in this small example or decode them a second time at runtime.
                var cols = XDocument.Load(Path.Combine(scratch, "carcols.meta"));
                var kits = cols.Root.Element("Kits");
                if (kits != null) kits.Elements("Item").Where(k => ((string)k.Element("kitName") ?? "").IndexOf("comet6", StringComparison.OrdinalIgnoreCase) < 0).Remove();
                cols.Root.Elements("Wheels").Remove();
                var wheel = source.ReadWheels().First(r => r.CategoryIndex >= 0 && !String.IsNullOrEmpty(r.WheelVariation));
                foreach (string name in new[] { wheel.WheelName, wheel.WheelVariation }) { var entry = source.WheelEntry(name); if (entry != null) WriteResource(entry, scratch); }
                cols.Root.Add(new XElement(WheelCatalog.Export(new[] { wheel }).Root.Element("Wheels"))); cols.Save(Path.Combine(scratch, "carcols.meta"));
                var variations = VehiclePackMetadata.Scope(XDocument.Load(Path.Combine(scratch, "carvariations.meta")), "comet6", "carvariations.meta"); variations.Save(Path.Combine(scratch, "carvariations.meta"));
                foreach (var pair in source.VehiclePackMeta("comet6")) pair.Value.Save(Path.Combine(scratch, pair.Key));
                var rpf = RpfFile.CreateNew(Path.GetDirectoryName(temporary), Path.GetFileName(temporary), RpfEncryption.OPEN);
                var mods = RpfFile.CreateDirectory(rpf.Root, "vehiclemods");
                foreach (string file in Directory.GetFiles(scratch))
                {
                    string name = Path.GetFileName(file);
                    bool part = name.EndsWith(".yft", StringComparison.OrdinalIgnoreCase) && name != "comet6.yft" && name != "comet6_hi.yft" || name.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase);
                    RpfFile.CreateFile(part ? mods : rpf.Root, name, File.ReadAllBytes(file), false);
                }
                if (File.Exists(output)) File.Replace(temporary, output, null); else File.Move(temporary, output);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
                // This exact direct child was created above; no user-supplied path is deleted.
                string parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
                string full = Path.GetFullPath(scratch);
                if (full.StartsWith(parent + "EgorikaTutorial-", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(full).TrimEnd('\\') + "\\" == parent && Directory.Exists(full)) Directory.Delete(full, true);
            }
        }
    }
}
