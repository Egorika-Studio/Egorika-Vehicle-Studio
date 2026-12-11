using System;
using System.IO;
using System.Text;

namespace SentinelViewer
{
    static class StudioDiagnostics
    {
        static bool installed;
        internal static void WheelImport(string kind, string[] paths, string stage, Exception error)
        {
            string report = DateTimeOffset.Now.ToString("O") + Environment.NewLine +
                "Egorika Vehicle Studio " + typeof(Viewer).Assembly.GetName().Version + Environment.NewLine +
                "Wheel source: " + kind + Environment.NewLine + "Stage: " + stage + Environment.NewLine +
                "Paths: " + String.Join(Environment.NewLine, paths ?? new string[0]) + Environment.NewLine +
                "Managed memory: " + GC.GetTotalMemory(false) + Environment.NewLine +
                "HRESULT: " + error.HResult.ToString("X8") + Environment.NewLine + error;
            string name = "wheel-import-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".txt";
            if (!Write(Path.Combine(StudioPaths.Root, "logs"), name, report)) Write(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EgorikaVehicleStudio", "logs"), name, report);
        }
        internal static void MetadataImport(MetadataImport.Result result)
        {
            string report = DateTimeOffset.Now.ToString("O") + Environment.NewLine + "Source: " + result.Source + Environment.NewLine +
                "Source file was not changed." + Environment.NewLine + String.Join(Environment.NewLine, result.Corrections.ConvertAll(text => "FIX: " + text)) + Environment.NewLine +
                String.Join(Environment.NewLine, result.Warnings.ConvertAll(text => "WARNING: " + text)) + Environment.NewLine + String.Join(Environment.NewLine, result.Infos.ConvertAll(text => "INFO: " + text));
            string name = "meta-import-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".txt";
            if (!Write(Path.Combine(StudioPaths.Root, "logs"), name, report)) Write(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EgorikaVehicleStudio", "logs"), name, report);
        }
        internal static void ProjectSave(string stage, string destination, string candidate, Exception error, int retries)
        {
            string report = DateTimeOffset.Now.ToString("O") + Environment.NewLine +
                "Egorika Vehicle Studio " + typeof(Viewer).Assembly.GetName().Version + Environment.NewLine +
                "Stage: " + stage + Environment.NewLine + "Destination: " + destination + Environment.NewLine +
                "Candidate: " + candidate + Environment.NewLine + "Retries: " + retries + Environment.NewLine +
                (error == null ? "Save completed after a transient file lock." : "HRESULT: " + error.HResult.ToString("X8") + Environment.NewLine + error);
            string name = "project-save-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".txt";
            if (!Write(Path.Combine(StudioPaths.Root, "logs"), name, report)) Write(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EgorikaVehicleStudio", "logs"), name, report);
        }
        internal static void Install()
        {
            if (installed) return; installed = true;
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                string report = DateTimeOffset.Now.ToString("O") + Environment.NewLine + "Egorika Vehicle Studio " + typeof(Viewer).Assembly.GetName().Version + Environment.NewLine + "Managed memory: " + GC.GetTotalMemory(false) + Environment.NewLine + Convert.ToString(e.ExceptionObject);
                string name = "crash-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".txt";
                if (!Write(Path.Combine(StudioPaths.Root, "logs"), name, report)) Write(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EgorikaVehicleStudio", "logs"), name, report);
            };
        }
        static bool Write(string folder, string name, string text)
        {
            try { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, name), text, new UTF8Encoding(false)); return true; }
            catch { return false; }
        }
    }
}
