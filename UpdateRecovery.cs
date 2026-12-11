using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Xml.Linq;

namespace SentinelViewer
{
    static class UpdateRecovery
    {
        static string State { get { return Path.Combine(StudioPaths.Root,"runtime","update-health.xml"); } }
        static string Hash(string path){using(var sha=SHA256.Create())using(var file=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");}
        static void Write(XElement state,string path) { string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{state.Save(temp);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);} }
        internal static void Record(string target,string backup)
        {
            string path=Path.Combine(Path.GetDirectoryName(target),"runtime","update-health.xml");Directory.CreateDirectory(Path.GetDirectoryName(path));Write(new XElement("update",new XAttribute("target",Path.GetFullPath(target)),new XAttribute("backup",Path.GetFullPath(backup)),new XAttribute("hash",Hash(target)),new XAttribute("backupHash",Hash(backup)),new XAttribute("status","pending"),new XAttribute("pid",0)),path);
        }
        static bool Valid(XElement state,string target)
        {
            if(state==null||!String.Equals((string)state.Attribute("target"),Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)||!File.Exists(target))return false;
            string backup=(string)state.Attribute("backup");if(String.IsNullOrEmpty(backup)||!File.Exists(backup))return false;
            string root=Path.GetFullPath(StudioDependencies.RuntimeDirectory(Path.GetDirectoryName(target))).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string dir=Path.GetDirectoryName(Path.GetFullPath(backup));
            return dir.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(dir).StartsWith(".egorika-update-",StringComparison.Ordinal)&&Path.GetFileName(backup)=="previous.exe"&&String.Equals(Hash(backup),(string)state.Attribute("backupHash"),StringComparison.OrdinalIgnoreCase)&&String.Equals(Hash(target),(string)state.Attribute("hash"),StringComparison.OrdinalIgnoreCase)&&StudioChannel.MatchesAssembly(backup)&&StudioChannel.MatchesAssembly(target)&&AssemblyName.GetAssemblyName(backup).Version<AssemblyName.GetAssemblyName(target).Version;
        }
        internal static bool Begin()
        {
            string target=typeof(StudioUpdate).Assembly.Location;if(!File.Exists(State))
            {
                string runtime=StudioDependencies.RuntimeDirectory(StudioPaths.Root);if(!Directory.Exists(runtime))return false;
                foreach(string folder in Directory.GetDirectories(runtime,".egorika-update-*")){string backup=Path.Combine(folder,"previous.exe"),marker=Path.Combine(folder,"ready.sha256.applying");if(File.Exists(backup)&&File.Exists(marker)&&String.Equals(File.ReadAllText(marker).Trim(),Hash(target),StringComparison.OrdinalIgnoreCase)){Record(target,backup);break;}}
            }
            if(!File.Exists(State))return false;XElement state;using(var reader=System.Xml.XmlReader.Create(State,new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit}))state=XElement.Load(reader);
            // A completed update has no recovery action to authorize. Do not inspect
            // old executables again on every ordinary startup.
            string status=(string)state.Attribute("status");if(status=="healthy")return false;
            if(!Valid(state,target))return false;
            int pid=(int?)state.Attribute("pid")??0;if(status=="launching"&&pid>0){try{using(var process=Process.GetProcessById(pid))if(!process.HasExited)return false;}catch(ArgumentException){}
                if(MessageBox.Show(Ui.Text("После обновления предыдущий запуск не дошел до готового интерфейса. Вернуться к предыдущей версии? Проекты и настройки сохранятся.", "The previous launch after updating did not reach a ready interface. Return to the previous version? Projects and settings are preserved."),StudioChannel.AppName,MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes){return StartRollback(state,target);}}
            state.SetAttributeValue("status","launching");state.SetAttributeValue("pid",Process.GetCurrentProcess().Id);Write(state,State);return false;
        }
        static bool StartRollback(XElement state,string target)
        {
            string folder=Path.GetDirectoryName((string)state.Attribute("backup")),helper=Path.Combine(folder,"rollback-helper.exe");File.Copy(target,helper,true);
            Process.Start(new ProcessStartInfo(helper,"--rollback-studio-update "+Process.GetCurrentProcess().Id+" \""+target+"\""){UseShellExecute=false,CreateNoWindow=true});return true;
        }
        internal static int Rollback(string pid,string target)
        {
            try
            {
                string statePath=Path.Combine(Path.GetDirectoryName(target),"runtime","update-health.xml");XElement state;using(var reader=System.Xml.XmlReader.Create(statePath,new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit}))state=XElement.Load(reader);
                try{using(var process=Process.GetProcessById(Int32.Parse(pid)))if(!process.WaitForExit(30000))throw new IOException("Application did not close.");}catch(ArgumentException){}
                if(!Valid(state,target))throw new InvalidDataException("Rollback identity does not match the installed client.");string backup=(string)state.Attribute("backup");File.Replace(backup,target,Path.Combine(Path.GetDirectoryName(backup),"failed-update.exe"));File.Delete(statePath);
                Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)});return 0;
            }catch(Exception ex){MessageBox.Show(ex.Message,"Vehicle Studio rollback");return 1;}
        }
        internal static void Healthy()
        {
            try{if(!File.Exists(State))return;XElement state;using(var reader=System.Xml.XmlReader.Create(State,new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit}))state=XElement.Load(reader);if((int?)state.Attribute("pid")!=Process.GetCurrentProcess().Id)return;state.SetAttributeValue("status","healthy");Write(state,State);}catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Xml.XmlException){}
        }
    }
}
