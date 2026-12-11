using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed class GameMetadataSearchEntry
    {
        internal GameMetadataFile File;
        internal GameMetadataRecord Record;
        internal string SearchText;
        public string Name { get { return Record == null ? File.Kind : Record.Name; } }
        public string Source { get { return File.Source; } }
        public string Kind { get { return File.Kind; } }
        public string Detail { get; internal set; }
        internal bool Matches(string query)
        {
            return MatchesTokens((query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }
        internal bool MatchesTokens(string[] tokens) { return tokens.All(token => SearchText.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0); }
    }

    sealed class GameMetadataSearchBatch
    {
        internal GameMetadataSearchEntry[] Entries;
        internal string[] Errors;
        internal int Completed, Total;
    }

    // Keep only searchable summaries, not every decoded XML document. All reads are serialized.
    sealed class GameMetadataSearchIndex
    {
        readonly GameMetadataFile[] files;
        readonly Func<GameMetadataFile, XDocument> read;
        readonly SemaphoreSlim reader = new SemaphoreSlim(1);
        readonly Dictionary<GameMetadataFile, GameMetadataSearchEntry[]> cache = new Dictionary<GameMetadataFile, GameMetadataSearchEntry[]>();
        static readonly HashSet<string> SearchNames = new HashSet<string>(new[]{"modelName", "kitName", "handlingName", "Name", "name", "wheelName", "wheelVariation", "modShopLabel"},StringComparer.Ordinal);
        internal GameMetadataSearchIndex(GameMetadataFile[] files, Func<GameMetadataFile, XDocument> read) { this.files = files; this.read = read; }
        internal int SourceCount(string kind) { return files.Count(file=>kind==null||file.Kind==kind); }

        internal GameMetadataSearchBatch Build(string kind, CancellationToken token, Action<GameMetadataSearchBatch> progress)
        {
            var sources = files.Where(file => kind == null || file.Kind == kind).ToArray();
            var entries = new List<GameMetadataSearchEntry>(); var errors = new List<string>(); int completed = 0;
            foreach(var file in sources)
            {
                token.ThrowIfCancellationRequested();
                reader.Wait(token);
                try
                {
                    token.ThrowIfCancellationRequested();
                    GameMetadataSearchEntry[] rows;
                    if(!cache.TryGetValue(file, out rows))
                    {
                        var document = read(file); token.ThrowIfCancellationRequested();
                        rows = GameMetadataSelection.Records(document, file.Kind).Select(record =>
                        {
                            var item = GameMetadataSelection.Entry(document, record);
                            var idNode = item.Element("id"); string id = idNode == null ? null : String.IsNullOrWhiteSpace(idNode.Value) ? (string)idNode.Attribute("value") : idNode.Value;
                            var names = item.DescendantsAndSelf().Where(node => SearchNames.Contains(node.Name.LocalName)).Select(node => node.Value).Distinct();
                            return new GameMetadataSearchEntry { File = file, Record = record, Detail = file.Kind + (String.IsNullOrWhiteSpace(id) ? "" : " · ID " + id) + " · " + file.Source,
                                SearchText = record.Name + " " + record.Section + " " + id + " " + file.Kind + " " + file.Source + " " + String.Join(" ", names) };
                        }).ToArray();
                        if(rows.Length==0) rows=new[]{new GameMetadataSearchEntry{File=file, Detail=file.Kind+" · "+file.Source, SearchText=file.Kind+" "+file.Source}};
                        cache.Add(file, rows);
                    }
                    entries.AddRange(rows);
                }
                catch(OperationCanceledException) { throw; }
                catch(Exception ex) { errors.Add(file.Source + ": " + ex.Message); }
                finally { reader.Release(); }
                completed++;
                if(progress != null && (completed == sources.Length || completed % 6 == 0))
                    progress(new GameMetadataSearchBatch { Entries = entries.ToArray(), Errors = errors.ToArray(), Completed = completed, Total = sources.Length });
            }
            return new GameMetadataSearchBatch { Entries = entries.ToArray(), Errors = errors.ToArray(), Completed = completed, Total = sources.Length };
        }

        internal XDocument Read(GameMetadataFile file, CancellationToken token)
        {
            if(!files.Contains(file)) throw new System.IO.InvalidDataException("Unknown metadata source.");
            reader.Wait(token);
            try { token.ThrowIfCancellationRequested(); var document = read(file); token.ThrowIfCancellationRequested(); return document; }
            finally { reader.Release(); }
        }
    }
}
