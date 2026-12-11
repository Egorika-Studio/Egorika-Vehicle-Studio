using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace SentinelViewer
{
    static class ReliableDownload
    {
        internal static void Copy(Uri uri,string target,long expected,string hash,Func<Uri,long,WebResponse> open,Action<long,long> progress,CancellationToken cancel)
        {
            if(expected<=0||expected>512L*1024*1024||!System.Text.RegularExpressions.Regex.IsMatch(hash??"",@"\A[a-fA-F0-9]{64}\z"))throw new InvalidDataException("Invalid download identity.");
            string partial=target+".part",identity=partial+".identity";string key=uri.GetLeftPart(UriPartial.Path)+"\n"+expected+"\n"+hash.ToLowerInvariant();
            if(!File.Exists(identity)||File.ReadAllText(identity)!=key){if(File.Exists(partial))File.Delete(partial);File.WriteAllText(identity,key);}
            long offset=File.Exists(partial)?new FileInfo(partial).Length:0;if(offset>expected){File.Delete(partial);offset=0;}
            if(offset<expected)
            {
                cancel.ThrowIfCancellationRequested();
                using(var response=open(uri,offset))
                {
                    var http=response as HttpWebResponse;
                    if(http!=null&&http.StatusCode==HttpStatusCode.PartialContent)
                    {
                        string range=http.Headers[HttpResponseHeader.ContentRange];var match=System.Text.RegularExpressions.Regex.Match(range??"",@"\Abytes (\d+)-(\d+)/(\d+)\z");long start,end,total;
                        if(!match.Success||!Int64.TryParse(match.Groups[1].Value,out start)||!Int64.TryParse(match.Groups[2].Value,out end)||!Int64.TryParse(match.Groups[3].Value,out total)||start!=offset||end<start||end>=expected||total!=expected){File.Delete(partial);throw new InvalidDataException("Invalid resumed download range.");}
                    }
                    else { if(http!=null&&http.StatusCode!=HttpStatusCode.OK)throw new InvalidDataException("Unexpected download status.");offset=0; }
                    using(var input=response.GetResponseStream())using(var output=new FileStream(partial,offset==0?FileMode.Create:FileMode.Append,FileAccess.Write,FileShare.Read))
                    {
                        var buffer=new byte[81920];int count;if(progress!=null)progress(offset,expected);
                        while((count=input.Read(buffer,0,buffer.Length))>0){cancel.ThrowIfCancellationRequested();if(output.Length+count>expected)throw new InvalidDataException("The download exceeds its published size.");output.Write(buffer,0,count);if(progress!=null)progress(output.Length,expected);}
                        output.Flush(true);
                    }
                }
            }
            if(new FileInfo(partial).Length!=expected)throw new IOException("Download interrupted; partial data retained for the next attempt.");
            bool matches;using(var sha=SHA256.Create())using(var input=File.OpenRead(partial)){string actual=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");matches=String.Equals(actual,hash,StringComparison.OrdinalIgnoreCase);}
            if(!matches){File.Delete(partial);throw new InvalidDataException("Download SHA-256 mismatch; invalid partial data removed.");}
            if(File.Exists(target))File.Delete(target);File.Move(partial,target);File.Delete(identity);
        }
        internal static WebResponse OpenPublic(Uri uri,long offset)
        {
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;var request=WebRequest.Create(uri);var http=request as HttpWebRequest;
            if(http!=null){http.UserAgent="EgorikaVehicleStudio";http.Timeout=30000;http.ReadWriteTimeout=30000;if(offset>0)http.AddRange(offset);}return request.GetResponse();
        }
    }
}
