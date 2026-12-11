using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed partial class WheelPackPanel
        {
            string lastAppliedPreview;
            readonly SemaphoreSlim previewGate = new SemaphoreSlim(1,1);
            sealed class PreparedWheel { internal List<Vehicle.Piece> Pieces; internal WheelRasterScene Raster; internal string[] Missing; internal string Key; }
            readonly Dictionary<string,PreparedWheel> previewCache = new Dictionary<string,PreparedWheel>();
            readonly Queue<string> previewOrder = new Queue<string>();
            readonly CheckBox originalPreview = new CheckBox { Content = Ui.Text("Исходный вариант", "Original version"), Margin = new Thickness(5), ToolTip = Ui.Text("Сравнить геометрию, привязку и rimRadius с исходной строкой. На авто не применяется.", "Compare geometry, binding and rimRadius with the source record. Does not apply it to the vehicle.") };
            void AddQualityControls(Panel options)
            {
                options.Children.Add(originalPreview); originalPreview.Click+=(s,e)=>Select(selected);
                options.Children.Add(Button(Ui.Text("Проверить колеса…", "Check wheels…"),CheckLibrary));
                options.Children.Add(Button(Ui.Text("Изменения…", "Changes…"),()=>{if(selected==null)return;MetadataReview.Show(Window.GetWindow(Root)??owner,()=>MetadataDiff.Compare(selected.Original==null?null:new XDocument(new XElement(selected.Original)),new XDocument(selected.ToXml(true)),selected.WheelName),Ui.Text("Изменения колеса", "Wheel changes"),false);}));
            }
            WheelRow PreviewRecord(WheelRow row)
            {
                if(originalPreview.IsChecked!=true||row.Original==null)return row;
                var copy=row.Copy();copy.WheelName=(string)row.Original.Element("wheelName")??row.WheelName;copy.WheelVariation=(string)row.Original.Element("wheelVariation")??"";copy.RimRadius=(string)(row.Original.Element("rimRadius")==null?null:row.Original.Element("rimRadius").Attribute("value"))??row.RimRadius;return copy;
            }
            static string FileIdentity(string path) { var file=new FileInfo(path); return path+"|"+(file.Exists?file.Length+"|"+file.LastWriteTimeUtc.Ticks:"missing"); }
            async Task<PreparedWheel> PreparePreview(WheelAsset asset,double? radius,TyrePreviewState state,int token)
            {
                string key=owner.wheelContextVersion+"|"+(owner.gameTextures==null?0:System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(owner.gameTextures))+"|"+FileIdentity(asset.File)+"|"+String.Join("|",asset.Textures.Select(FileIdentity))+"|"+state+"|"+(radius.HasValue?radius.Value.ToString("R",CultureInfo.InvariantCulture):"");
                PreparedWheel cached;if(previewCache.TryGetValue(key,out cached))return cached;
                await previewGate.WaitAsync();try{
                    if(token!=selectionVersion||!Root.IsLoaded)return null;if(previewCache.TryGetValue(key,out cached))return cached;
                    var builder=new Vehicle(owner.gameTextures??owner.wheelSharedTextures);var prepared=await Task.Run(()=>{var geometry=builder.WheelThumbnailPieces(asset.File,asset.Textures,radius,state);return new PreparedWheel{Key=key,Pieces=geometry,Raster=new WheelRasterScene(geometry),Missing=builder.WheelMissingTextures};});
                    if(token!=selectionVersion)return null;previewCache[key]=prepared;previewOrder.Enqueue(key);while(previewOrder.Count>6)previewCache.Remove(previewOrder.Dequeue());return prepared;
                }finally{previewGate.Release();}
            }
            async void CheckLibrary()
            {
                if(busy)return;CommitPendingPickers();var snapshot=rows.Where(row=>row.CategoryIndex>=0).Select(row=>row.Copy()).ToArray();var window=new Window{Owner=Window.GetWindow(Root)??owner,Title=Ui.Text("Проверка колес", "Wheel checks"),Width=950,Height=510};StudioTheme.Apply(window);var root=new DockPanel{Margin=new Thickness(10)};window.Content=root;var progress=new TextBlock{TextWrapping=TextWrapping.Wrap};DockPanel.SetDock(progress,Dock.Top);root.Children.Add(progress);var grid=CreateMetadataConflictGrid();root.Children.Add(grid);var issues=new List<MetadataIssue>();var cancel=new CancellationTokenSource();window.Closed+=(s,e)=>{cancel.Cancel();cancel.Dispose();};window.Show();
                try{for(int i=0;i<snapshot.Length;i++){
                    if(cancel.IsCancellationRequested)return;var row=snapshot[i];progress.Text=(i+1)+" / "+snapshot.Length+" · "+row.WheelName;double radius;
                    if(!Double.TryParse((row.RimRadius??"").Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out radius)||Double.IsNaN(radius)||Double.IsInfinity(radius)||radius<=0)issues.Add(new MetadataIssue{Location=row.WheelName+" / rimRadius",Message=Ui.Text("Требуется положительное конечное число.", "A positive finite radius is required.")});
                    if(String.IsNullOrWhiteSpace(row.ModShopLabel))issues.Add(new MetadataIssue{Location=row.WheelName+" / modShopLabel",Message=Ui.Text("Не задан ключ названия.", "No display-name key is assigned.")});
                    foreach(string name in new[]{row.WheelName,row.WheelVariation}.Where(name=>!String.IsNullOrEmpty(name)).Distinct(StringComparer.OrdinalIgnoreCase))try{var asset=await owner.ResolveWheelAsset(row,name);if(!File.Exists(asset.File))throw new FileNotFoundException(name);}catch(Exception ex){issues.Add(new MetadataIssue{Location=row.WheelName+" / "+name,Message=ex.Message});}
                    if(row.WheelVariation==row.WheelName)issues.Add(new MetadataIssue{Info=true,Location=row.WheelName,Message=Ui.Text("Обычная и заказная используют одну модель. Допустимо, если так задумано.", "Standard and custom use the same asset; valid if intentional.")});
                    grid.ItemsSource=issues.ToArray();await Task.Delay(1);
                }progress.Text=Ui.Text("Проверено строк: ", "Checked records: ")+snapshot.Length+" · "+Ui.Text("замечаний: ", "issues: ")+issues.Count+". "+Ui.Text("Текстуры выбранного колеса проверяются в 3D-превью. Проверка не меняет привязки и не блокирует экспорт.", "The selected wheel's textures are checked in 3D preview. Checks do not alter bindings or block export.");}
                catch(Exception ex){progress.Text=ex.Message;}finally{}
            }
        }
    }
}
