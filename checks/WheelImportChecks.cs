using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Xml.Linq;

class WheelImportChecks
{
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static object Call(Type t, object obj, string name, params object[] args) { try { return t.GetMethod(name,F).Invoke(obj,args); } catch(TargetInvocationException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; } }
    [STAThread] static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        try
        {
            var assembly=Assembly.LoadFrom(args[0]); var viewer=assembly.GetType("SentinelViewer.Viewer");
            Call(assembly.GetType("SentinelViewer.StudioDependencies"),null,"RegisterResolver");
            Call(assembly.GetType("SentinelViewer.Ui"),null,"UseEnglishForCheck");
            new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var gameType=assembly.GetType("SentinelViewer.GameTextures"); var game=Activator.CreateInstance(gameType,F,null,new object[]{args[1]},null);
            var lines=new List<string>(); Call(viewer,null,"CheckWheelsAndSources",game,lines);
            foreach(var line in lines)Console.WriteLine("PASS "+line);
            string work=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wheel-import-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
            var catalog=assembly.GetType("SentinelViewer.WheelCatalog");
            XDocument doc=XDocument.Parse("<CVehicleModelInfoVarGlobal><Wheels><Item><Item><wheelName>test_normal</wheelName><wheelVariation>test_custom</wheelVariation><modShopLabel>WHEEL</modShopLabel><rimRadius value='0.398'/><rear value='false'/></Item></Item></Wheels></CVehicleModelInfoVarGlobal>");
            doc.Save(Path.Combine(work,"carcols.meta")); Directory.CreateDirectory(Path.Combine(work,"stream"));
            File.WriteAllBytes(Path.Combine(work,"stream","test_normal.ydr"),new byte[0]);File.WriteAllBytes(Path.Combine(work,"stream","test_custom.ydr"),new byte[0]);File.WriteAllBytes(Path.Combine(work,"stream","extra.ydr"),new byte[0]);
            var rows=((IEnumerable)Call(catalog,null,"FromFolder",work,null)).Cast<object>().ToArray();
            if(rows.Length!=2)throw new Exception("FiveM folder lost or duplicated meta-assigned/custom/loose models");
            Console.WriteLine("PASS FiveM folder metadata and loose YDR discovery; normal/custom pair not duplicated");
            string marker="wheel-import-regression-"+Guid.NewGuid().ToString("N");
            Call(assembly.GetType("SentinelViewer.StudioDiagnostics"),null,"WheelImport","folder",new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"fixture")},marker,new IOException("Fixture failed",new InvalidDataException("Inner cause")));
            var files=(IDictionary)Call(assembly.GetType("SentinelViewer.SupportReport"),null,"Collect",AppDomain.CurrentDomain.BaseDirectory,"Fixture",true);
            string text=String.Join("\n",files.Values.Cast<string>());
            if(!text.Contains(marker)||!text.Contains("System.IO.InvalidDataException")||text.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))throw new Exception("Wheel log missing from support report or user profile was not redacted");
            Console.WriteLine("PASS wheel import diagnostics include kind/stage/nested exception and sanitized optional support report");
            Console.WriteLine("FAILURES=0");return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
