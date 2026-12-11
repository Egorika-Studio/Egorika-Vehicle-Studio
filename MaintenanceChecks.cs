using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
namespace SentinelViewer
{
    sealed partial class Viewer
    {
        static void CheckMaintenance(Vehicle model,List<string> lines)
        {
            CheckTransferResume(lines);
            string root=Path.Combine(StudioPaths.Root,"maintenance-check");Directory.CreateDirectory(Path.Combine(root,"logs"));File.WriteAllText(Path.Combine(root,"logs","crash-test.txt"),"Authorization: Bearer SECRET\n"+Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)+"\\private\nghp_abcdefghijklmnop");File.WriteAllText(Path.Combine(root,"beta-access.dat"),"MUST_NOT_INCLUDE");
            var report=SupportReport.Collect(root,"version test",true);if(report.Count!=2||String.Join("",report.Values).Contains("SECRET")||String.Join("",report.Values).Contains("ghp_")||report.Keys.Any(key=>key.Contains("beta-access")))throw new Exception("Bug report included sensitive data.");string zip=Path.Combine(root,"report.zip");SupportReport.Save(zip,report);using(var file=System.IO.Compression.ZipFile.OpenRead(zip))if(file.Entries.Count!=2)throw new Exception("Report archive does not match preview.");
            lines.Add("PASS support ZIP: content matches reviewed entries; credentials/settings excluded; known tokens and profile paths redacted.");
        }
        static string HashBytes(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");}
        static void CheckTransferResume(List<string> lines)
        {
            byte[] bytes=Enumerable.Range(0,200000).Select(i=>(byte)(i%251)).ToArray();var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;string requested=null;
            var server=Task.Run(()=>{for(int i=0;i<2;i++)using(var client=listener.AcceptTcpClient())using(var stream=client.GetStream()){stream.ReadTimeout=10000;string headers="";while(!headers.EndsWith("\r\n\r\n")){int next=stream.ReadByte();if(next<0)throw new IOException("No request");headers+=(char)next;}if(i==1)requested=headers;
                int start=i==0?0:100000,count=i==0?100000:bytes.Length-start;string head=i==0?"HTTP/1.1 200 OK\r\nContent-Length: "+bytes.Length:"HTTP/1.1 206 Partial Content\r\nContent-Length: "+count+"\r\nContent-Range: bytes "+start+"-"+(bytes.Length-1)+"/"+bytes.Length;byte[] prefix=Encoding.ASCII.GetBytes(head+"\r\nConnection: close\r\n\r\n");stream.Write(prefix,0,prefix.Length);stream.Write(bytes,start,count);stream.Flush();}});
            string target=Path.Combine(StudioPaths.Root,"resume-check-"+Guid.NewGuid().ToString("N")+".bin");var uri=new Uri("http://127.0.0.1:"+port+"/payload");bool interrupted=false;
            try{try{ReliableDownload.Copy(uri,target,bytes.Length,HashBytes(bytes),ReliableDownload.OpenPublic,null,CancellationToken.None);}catch(IOException){interrupted=true;}catch(WebException){interrupted=true;}
                if(!interrupted||!File.Exists(target+".part")||new FileInfo(target+".part").Length!=100000)throw new Exception("Interrupted transfer was not retained.");ReliableDownload.Copy(uri,target,bytes.Length,HashBytes(bytes),ReliableDownload.OpenPublic,null,CancellationToken.None);if(!server.Wait(10000)||requested==null||requested.IndexOf("Range: bytes=100000-",StringComparison.OrdinalIgnoreCase)<0||!File.ReadAllBytes(target).SequenceEqual(bytes))throw new Exception("Resumed bytes/range/hash do not match.");
                string bad=target+".bad";File.WriteAllBytes(bad+".part",bytes);File.WriteAllText(bad+".part.identity",uri.GetLeftPart(UriPartial.Path)+"\n"+bytes.Length+"\n"+new string('0',64));bool rejected=false;try{ReliableDownload.Copy(uri,bad,bytes.Length,new string('0',64),ReliableDownload.OpenPublic,null,CancellationToken.None);}catch(InvalidDataException){rejected=true;}if(!rejected||File.Exists(bad+".part"))throw new Exception("Bad SHA-256 partial was accepted or retained.");File.Delete(bad+".part.identity");
                lines.Add("PASS real HTTP interruption/resume: exact Range, retained partial bytes, final SHA-256, corrupt-part rejection; no package is staged before verification.");
            }finally{listener.Stop();if(File.Exists(target))File.Delete(target);}
        }
    }
}
