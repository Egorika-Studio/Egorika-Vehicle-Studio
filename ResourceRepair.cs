using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace SentinelViewer
{
    static class ResourceRepair
    {
        static string Folder { get { return Path.Combine(StudioPaths.Root,"runtime","resource-repair"); } }
        internal static void Prepare()
        {
            Directory.CreateDirectory(Folder);var release=StudioUpdate.SupportRelease();string zip=Path.Combine(Folder,"support.zip");StudioUpdate.DownloadVerified(release,zip);
            using(var archive=ZipFile.OpenRead(zip)){if(archive.Entries.Count<10)throw new InvalidDataException("Incomplete repair archive.");}
            File.WriteAllText(Path.Combine(Folder,"ready.txt"),StudioChannel.ResourceVersion+"\n"+release.Hash);
        }
        internal static void Apply()
        {
            string marker=Path.Combine(Folder,"ready.txt"),zip=Path.Combine(Folder,"support.zip");if(!File.Exists(marker))return;var fields=File.ReadAllLines(marker);
            if(fields.Length!=2||!StudioChannel.AcceptsResources(fields[0])||!File.Exists(zip))return;
            using(var sha=System.Security.Cryptography.SHA256.Create())using(var input=File.OpenRead(zip))if(!String.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-",""),fields[1],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Repair package hash mismatch.");
            StudioDependencies.InstallSupportFiles(zip,StudioPaths.Root);File.Delete(marker);File.Delete(zip);
        }
    }
    sealed partial class Viewer
    {
        async void RepairApplicationFiles()
        {
            if(checkingStudioUpdate)return;
            if(MessageBox.Show(this,Ui.Text("Скачать проверенный пакет ресурсов этой версии? Восстановление выполнится при следующем запуске. Настройки и проекты сохранятся.", "Download this version's verified support package? Repair will run at the next launch. Settings and projects are preserved."),AppName,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            checkingStudioUpdate=true;try{status.Text=Ui.Text("Подготавливаю восстановление…", "Preparing repair…");await Task.Run(()=>ResourceRepair.Prepare());status.Text=Ui.Text("Восстановление готово. Перезапустите программу.", "Repair ready. Restart the application.");MessageBox.Show(this,status.Text,AppName);}catch(Exception ex){MessageBox.Show(this,ex.Message,AppName);}finally{checkingStudioUpdate=false;}
        }
    }
}
