using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    static class ProjectArchive
    {
        // Per-vehicle projects can contain high-resolution textures and bundled wheel packs.
        internal const long ManifestLimit=64L*1024*1024, XmlLimit=256L*1024*1024;
        internal const long AssetLimit=1024L*1024*1024, TotalLimit=8L*1024*1024*1024;
        internal const int EntryLimit=16384, DepthLimit=128, NodeLimit=2000000;
        internal static void Inspect(ZipArchive zip)
        {
            if(zip.Entries.Count>EntryLimit)throw new InvalidDataException("Project has too many archive entries.");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
            foreach(var entry in zip.Entries)
            {
                if(!names.Add(entry.FullName))throw new InvalidDataException("Duplicate project archive entry.");
                if(entry.FullName.IndexOf('/')<0&&entry.FullName.IndexOf('\\')<0&&Path.GetExtension(entry.FullName).Equals(".json",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(Ui.Text("Проект содержит данные недоступного расширения. Откройте оригинал в сборке с этим расширением: ","This project contains data for an unavailable extension. Open the original in a build that supports it: ")+entry.FullName);
                long limit=entry.FullName=="project.xml"?ManifestLimit:IsXml(entry.FullName)?XmlLimit:AssetLimit;
                if(entry.Length<0||entry.Length>limit||entry.Length>TotalLimit-total)throw new InvalidDataException("Project archive exceeds its uncompressed size limits.");
                total+=entry.Length;
            }
        }
        internal static bool IsXml(string name){string ext=Path.GetExtension(name);return ext.Equals(".xml",StringComparison.OrdinalIgnoreCase)||ext.Equals(".meta",StringComparison.OrdinalIgnoreCase);}
        internal static XElement ReadXml(Stream stream,long limit)
        {
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=limit};
            // Validate depth before building LINQ's recursive tree representation.
            using(var memory=new MemoryStream())
            {
                Copy(stream,memory,limit,null);memory.Position=0;int nodes=0;
                using(var reader=XmlReader.Create(memory,settings)){while(reader.Read())if(reader.Depth>DepthLimit||++nodes>NodeLimit)throw new InvalidDataException("Project XML is too deeply nested or complex.");}
                memory.Position=0;using(var reader=XmlReader.Create(memory,settings))return XElement.Load(reader);
            }
        }
        internal static void Copy(Stream input,Stream output,long limit,long? expected)
        {
            byte[] buffer=new byte[65536];long count=0;int read;
            while((read=input.Read(buffer,0,buffer.Length))>0)
            {
                if(read>limit-count||expected.HasValue&&read>expected.Value-count)throw new InvalidDataException("Project entry expanded beyond its declared size or limit.");
                output.Write(buffer,0,read);count+=read;
            }
            if(expected.HasValue&&count!=expected.Value)throw new InvalidDataException("Truncated project archive entry.");
        }
        internal static XElement Manifest(ZipArchiveEntry entry)
        {
            if(entry==null)throw new InvalidDataException("The archive has no project.");
            using(var source=entry.Open())using(var bytes=new MemoryStream()){Copy(source,bytes,ManifestLimit,entry.Length);bytes.Position=0;return ReadXml(bytes,ManifestLimit);}
        }
        internal static XDocument ReadBaseline(XElement node)
        {
            if(node==null)throw new InvalidDataException("Missing embedded project XML.");
            if(node.HasElements)return new XDocument(new XElement(node.Elements().Single()));
            if(node.Value.Length>ManifestLimit)throw new InvalidDataException("Embedded project XML is too large.");
            using(var bytes=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(node.Value)))return new XDocument(ReadXml(bytes,ManifestLimit));
        }
        internal static void Cleanup(string ownedDirectory)
        {
            // Called only for a newly-created, previously nonexistent extraction root.
            if(String.IsNullOrEmpty(ownedDirectory))return;string full=Path.GetFullPath(ownedDirectory);
            if(Directory.Exists(full)&&(File.GetAttributes(full)&FileAttributes.ReparsePoint)==0)Directory.Delete(full,true);
        }
    }
}
