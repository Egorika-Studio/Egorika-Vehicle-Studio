using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace SentinelViewer
{
    static class MetaExport
    {
        sealed class Pending
        {
            internal string Path, Temporary, Backup;
            internal XDocument Document;
            internal bool Existed, Committed;
        }

        internal static void WriteCarcolsBundle(string path, XDocument carcols, XDocument variations, bool vehicleOnly, string model)
        {
            var files = new List<Pending> { new Pending { Path = System.IO.Path.GetFullPath(path), Document = carcols } };
            if (variations != null)
            {
                string companion = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(files[0].Path), "carvariations.meta");
                if (String.Equals(companion, files[0].Path, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose a carcols filename different from carvariations.meta.");
                var output = new XDocument(variations);
                if (vehicleOnly && File.Exists(companion))
                {
                    var existing = VehicleMetadata.Read(companion);
                    if (existing.Root == null || existing.Root.Name != "CVehicleModelInfoVariation" || existing.Root.Element("variationData") == null) throw new InvalidDataException("The adjacent carvariations.meta is not a valid variation file.");
                    var incoming = output.Root.Element("variationData").Elements("Item").First(item => String.Equals((string)item.Element("modelName"), model, StringComparison.OrdinalIgnoreCase));
                    var entries = existing.Root.Element("variationData").Elements("Item").Where(item => String.Equals(((string)item.Element("modelName") ?? "").Trim(), model, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (entries.Length == 0) existing.Root.Element("variationData").Add(new XElement(incoming));
                    else { entries[0].ReplaceWith(new XElement(incoming)); foreach (var extra in entries.Skip(1)) extra.Remove(); }
                    output = existing;
                }
                files.Add(new Pending { Path = companion, Document = output });
            }
            bool finished = false;
            try
            {
                foreach (var file in files)
                {
                    string suffix = "." + Guid.NewGuid().ToString("N"); file.Temporary = file.Path + suffix + ".tmp"; file.Backup = file.Path + suffix + ".bak"; file.Existed = File.Exists(file.Path);
                    using (var stream = File.Create(file.Temporary)) TuningEditor.WriteCarcols(file.Document, stream);
                }
                foreach (var file in files)
                { if (file.Existed) File.Replace(file.Temporary, file.Path, file.Backup); else File.Move(file.Temporary, file.Path); file.Committed = true; }
                finished = true;
            }
            catch
            {
                foreach (var file in files.Where(item => item.Committed).Reverse())
                { if (file.Existed && File.Exists(file.Backup)) File.Replace(file.Backup, file.Path, null); else if (!file.Existed) File.Delete(file.Path); }
                throw;
            }
            finally
            {
                foreach (var file in files) { if (file.Temporary != null && File.Exists(file.Temporary)) File.Delete(file.Temporary); if ((finished || !file.Committed) && file.Backup != null && File.Exists(file.Backup)) File.Delete(file.Backup); }
            }
        }
    }
}
