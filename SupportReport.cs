using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace SentinelViewer
{
    static class SupportReport
    {
        internal static string WindowsInfo() { try { using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))return key==null?Environment.OSVersion.ToString():Convert.ToString(key.GetValue("ProductName"))+" / build "+Convert.ToString(key.GetValue("CurrentBuildNumber"))+" / "+Convert.ToString(key.GetValue("DisplayVersion")); } catch(System.Security.SecurityException){return Environment.OSVersion.ToString();} }
        internal static string Sanitize(string text)
        {
            text = Regex.Replace(text ?? "", @"(?i)\bBearer\s+\S+", "Bearer [REDACTED]");
            text = Regex.Replace(text, @"\b(?:github_pat_[A-Za-z0-9_]+|gh[pousr]_[A-Za-z0-9_]+)\b", "[REDACTED]");
            text = Regex.Replace(text, @"(?im)^.*(?:authorization|password|access[_ -]?token|beta-access\.dat|credential).*$", "[Sensitive line omitted]");
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if(!String.IsNullOrEmpty(home))text=Regex.Replace(text,Regex.Escape(home),"%USERPROFILE%",RegexOptions.IgnoreCase);
            return text;
        }
        internal static Dictionary<string,string> Collect(string folder,string summary,bool logs)
        {
            var result=new Dictionary<string,string>{{"report.txt",Sanitize(summary)}};
            if(logs){string logFolder=Path.Combine(folder,"logs");if(Directory.Exists(logFolder))foreach(var file in new DirectoryInfo(logFolder).GetFiles("*.txt").Where(file=>file.Name.StartsWith("crash-")||file.Name.StartsWith("project-save-")||file.Name.StartsWith("meta-import-")||file.Name.StartsWith("wheel-import-")).OrderByDescending(file=>file.LastWriteTimeUtc).Take(5)){if(file.Length>512*1024)continue;try{result["logs/"+file.Name]=Sanitize(File.ReadAllText(file.FullName));}catch(IOException){}}}
            return result;
        }
        internal static void Save(string path,Dictionary<string,string> files)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{using(var output=File.Create(temp))using(var zip=new ZipArchive(output,ZipArchiveMode.Create))foreach(var pair in files){if(pair.Key.Contains("..")||Path.IsPathRooted(pair.Key))throw new InvalidDataException("Invalid report entry.");using(var writer=new StreamWriter(zip.CreateEntry(pair.Key).Open(),new UTF8Encoding(false)))writer.Write(pair.Value);}ProjectStorage.Commit(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
    sealed partial class Viewer
    {
        void ShowSupportReport()
        {
            var window=new Window{Owner=this,Icon=Icon,Title=Ui.Text("Отчет об ошибке", "Bug report"),Width=850,Height=600,MinWidth=550,MinHeight=350,WindowStartupLocation=WindowStartupLocation.CenterOwner};StudioTheme.Apply(window);var root=new DockPanel{Margin=new Thickness(10)};window.Content=root;PrepareTutorialOwnedWindow(window);
            var note=new TextBlock{Text=Ui.Text("Отчет сохраняется в ZIP. Ничего не отправляется автоматически. Проверьте содержимое ниже; проекты, модели, настройки и ключи доступа в архив не добавляются.", "The report is saved as a ZIP; nothing is sent automatically. Review the content below. Projects, models, settings and access credentials are not included."),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3)};DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
            var logs=new CheckBox{Content=Ui.Text("Добавить до пяти последних журналов", "Include up to five recent logs"),Margin=new Thickness(3)};DockPanel.SetDock(logs,Dock.Top);root.Children.Add(logs);
            var materials=new CheckBox{Content=Ui.Text("Добавить диагностику материалов", "Include material diagnostics"),Margin=new Thickness(3)};DockPanel.SetDock(materials,Dock.Top);root.Children.Add(materials); string materialText=null;
            var description=new TextBox{Height=65,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,ToolTip=Ui.Text("Опишите действия до ошибки и ожидаемый результат.", "Describe the steps and expected result.")};DockPanel.SetDock(description,Dock.Top);root.Children.Add(description);
            var preview=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Dictionary<string,string> files=null;
            Action update=()=>{string text="Vehicle Studio "+StudioChannel.DetailVersion+Environment.NewLine+"OS: "+SupportReport.WindowsInfo()+" / x64 process: "+Environment.Is64BitProcess+Environment.NewLine+"CLR: "+Environment.Version+Environment.NewLine+"Model: "+Path.GetFileName(currentNormal)+Environment.NewLine+"Render: "+renderMode.SelectedIndex+" / WPF tier "+(System.Windows.Media.RenderCapability.Tier>>16)+Environment.NewLine+"LOD: "+Convert.ToString(levels.SelectedItem)+Environment.NewLine+"Workspace: "+String.Join(",",panes.Select(pane=>pane.Kind))+Environment.NewLine+"Missing textures: "+(vehicle==null?"":String.Join(", ",vehicle.MissingTextures))+Environment.NewLine+"Texture errors: "+(vehicle==null?"":String.Join("; ",vehicle.TextureErrors))+Environment.NewLine+"Description: "+description.Text;
                files=SupportReport.Collect(StudioPaths.Root,text,logs.IsChecked==true);if(materials.IsChecked==true&&materialText!=null)files["materials.txt"]=SupportReport.Sanitize(materialText);preview.Text=String.Join(Environment.NewLine+Environment.NewLine,files.Select(pair=>"=== "+pair.Key+" ==="+Environment.NewLine+pair.Value));};
            var save=Button(Ui.Text("Сохранить ZIP…", "Save ZIP…"),()=>{var picker=new SaveFileDialog{Filter="ZIP|*.zip",FileName="VehicleStudio-report-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".zip"};if(picker.ShowDialog(window)==true)try{update();SupportReport.Save(picker.FileName,files);window.Close();status.Text=picker.FileName;}catch(Exception ex){MessageBox.Show(window,ex.Message);}});DockPanel.SetDock(save,Dock.Bottom);root.Children.Add(save);root.Children.Add(preview);logs.Checked+=(s,e)=>update();logs.Unchecked+=(s,e)=>update();description.TextChanged+=(s,e)=>update();materials.Checked+=async(s,e)=>{materials.IsEnabled=false;try{var model=vehicle;if(model!=null){var pieces=model.Levels.Values.SelectMany(items=>items).ToArray();var rows=await System.Threading.Tasks.Task.Run(()=>model.InspectMaterials(pieces));materialText=String.Join(Environment.NewLine,rows.Select(row=>String.Join(" | ",row.Material,row.Shader,row.Slot,row.Texture,row.Status,row.Source)));}update();}catch(Exception ex){preview.Text=ex.Message;}finally{materials.IsEnabled=true;}};materials.Unchecked+=(s,e)=>update();update();window.Show();
        }
    }
}
