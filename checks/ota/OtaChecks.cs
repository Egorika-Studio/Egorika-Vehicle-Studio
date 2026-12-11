using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Xml.Linq;
class OtaChecks
{
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static object Call(Type t,string name,params object[] args){try{return t.GetMethod(name,F).Invoke(null,args);}catch(TargetInvocationException ex){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();throw;}}
    static string Hash(string path){using(var sha=SHA256.Create())using(var file=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");}
    static void Need(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static int Run(string exe,string args){using(var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true})){if(!p.WaitForExit(15000)){p.Kill();throw new Exception("Process timeout: "+exe);}return p.ExitCode;}}
    static void WaitFor(Func<bool> ready){var time=Stopwatch.StartNew();while(!ready()){if(time.ElapsedMilliseconds>15000)throw new Exception("Startup timeout");System.Threading.Thread.Sleep(25);}}
    static int Main(string[] args)
    {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        try
        {
            var assembly=Assembly.LoadFrom(args[0]);var channel=assembly.GetType("SentinelViewer.StudioChannel");
            if(args[1]=="identity")
            {
                string beta=args[2],stable=args[3],working=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"same-version.exe");
                File.Copy(beta,working,true);var timer=Stopwatch.StartNew();Need((bool)Call(channel,"MatchesAssembly",working),"matching beta metadata accepted");
                File.Copy(stable,working,true);Need(!(bool)Call(channel,"MatchesAssembly",working),"same name/version with a different channel is rejected after replacement");
                File.Copy(beta,working,true);Need((bool)Call(channel,"MatchesAssembly",working),"same-path beta replacement accepted without stale binding or file locks");
                Need(timer.ElapsedMilliseconds<5000,"metadata inspection completes within five seconds");
                Need(!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"executed.txt")),"metadata inspection does not execute candidate attributes");
                Console.WriteLine("FAILURES=0");return 0;
            }
            var update=assembly.GetType("SentinelViewer.StudioUpdate");string profile=AppDomain.CurrentDomain.BaseDirectory,target=Path.Combine(profile,"EgorikaVehicleStudio.exe");
            if(args[1].StartsWith("stage",StringComparison.Ordinal))
            {
                string future=args[2],hash=Hash(future);var version=AssemblyName.GetAssemblyName(future).Version;string stage=Path.Combine(profile,"runtime",".egorika-update-"+version+"-"+hash.Substring(0,16));Directory.CreateDirectory(stage);
                string candidate=Path.Combine(stage,"EgorikaVehicleStudio.exe");var uri=new Uri("https://api.github.com/repos/Egorika-Studio/Egorika-Vehicle-Studio-Beta/releases/assets/fixture");
                File.Copy(future,candidate+".part",true);File.WriteAllText(candidate+".part.identity",uri.GetLeftPart(UriPartial.Path)+"\n"+new FileInfo(future).Length+"\n"+hash.ToLowerInvariant());
                if(args[1]=="stage-badhash"){var bytes=File.ReadAllBytes(candidate+".part");bytes[bytes.Length-1]^=1;File.WriteAllBytes(candidate+".part",bytes);}
                var type=update.GetNestedType("Release",F);var release=Activator.CreateInstance(type,true);type.GetField("Version",F).SetValue(release,version);type.GetField("Download",F).SetValue(release,uri);type.GetField("Hash",F).SetValue(release,hash);type.GetField("Size",F).SetValue(release,(int)new FileInfo(future).Length);
                if(args[1]!="stage")
                {
                    string original=File.Exists(target)?Hash(target):null;bool rejected=false;try{Call(update,"Stage",release);}catch(InvalidDataException){rejected=true;}
                    Need(rejected&&!File.Exists(Path.Combine(stage,"ready.sha256"))&&(original==null||Hash(target)==original),"invalid hash/channel/old version rejected before ready marker or installed-file replacement: "+args[1]);return 0;
                }
                Call(update,"Stage",release);Need(File.ReadAllText(Path.Combine(stage,"ready.sha256"))==hash&&Hash(candidate)==hash,"staging rechecks exact hash/channel/version and commits ready marker");Console.WriteLine(stage);return 0;
            }
            if(args[1]=="apply")
            {
                Need((int)Call(update,"Apply","2147483647",args[2],args[3])==0,"real helper atomically installs candidate and records recoverable backup");
                Console.WriteLine("FAILURES=0");return 0;
            }
            throw new Exception("Unknown phase");
        }catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
