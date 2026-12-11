using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;
namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class EditState
        {
            internal XDocument CarcolsBase, CarcolsComparison, VariationComparison;internal XElement Xml;internal string[] Parts,Assets;internal Dictionary<string,string> Origins;internal string WheelModel;internal string[] WheelTextures;
        }
        sealed class EditStep { internal EditState Before,After;internal string Name;internal DateTime Time; }
        readonly List<EditStep> editSteps=new List<EditStep>();int editCursor;EditState editBaseline;bool historyQueued,applyingHistory;object historyTyping;DateTime historyTime;
        static bool ValidHistoryPaint(string value)
        {
            string hex=(value??"").Trim().TrimStart('#');uint rgb;
            return hex.Length==0||String.Equals(hex,"Chrome",StringComparison.OrdinalIgnoreCase)||hex.Length==6&&UInt32.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out rgb);
        }
        string HistoryPaint(int layer)
        {
            string value=paintFields[layer].Text;if(ValidHistoryPaint(value))return value;
            var previous=editBaseline==null?null:editBaseline.Xml.Element("colors").Elements("color").FirstOrDefault(color=>(int)color.Attribute("layer")==layer);
            return previous==null?"":previous.Value;
        }
        EditState CaptureEditState()
        {
            if(vehicle==null||tuningEditor==null)return null;
            var data=EnsureVehicleMetadata();
            XDocument carcolsBase;var editor=tuningEditor.CaptureUndoProject(out carcolsBase);
            var parts=tuningEditor.PreviewParts;var wheels=CaptureWheelSettings();
            var assets=editBaseline!=null&&XNode.DeepEquals(wheels,editBaseline.Xml.Element("wheelSettings"))?editBaseline.Assets:WheelProjectAssets().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new EditState{CarcolsBase=carcolsBase,CarcolsComparison=tuningEditor.ComparisonSource,VariationComparison=data.OriginalVariations,Xml=new XElement("edits",editor,new XElement("variations",new XElement(data.Variations.Root)),new XElement(data.Lights),wheels,CaptureStanceSettings(),new XElement("colors",paintFields.Select(p=>new XElement("color",new XAttribute("layer",p.Key),new XAttribute("finish",ChannelFinish(p.Key)),HistoryPaint(p.Key)))),new XElement("active",tuningChoices.Values.Where(c=>c.Enabled).Select(c=>new XElement("part",Array.IndexOf(parts,c.Part))))),Parts=parts.Select(p=>p.FilePath).ToArray(),Assets=assets,Origins=assets.GroupBy(OriginalWheelAssetPath,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase),WheelModel=wheelFile,WheelTextures=wheelTextures.ToArray()};
        }
        void ResetEditHistory(){editSteps.Clear();editCursor=0;editBaseline=null;historyTyping=null;}
        void EnsureEditBaseline(){if(!TutorialActive&&!loading&&!applyingHistory&&editBaseline==null)editBaseline=CaptureEditState();}
        void QueueEditHistory()
        {
            if(loading||applyingHistory||historyQueued||vehicle==null)return;historyQueued=true;
            Dispatcher.BeginInvoke(new Action(()=>{historyQueued=false;RecordEditHistory();}),DispatcherPriority.ContextIdle);
        }
        void RecordEditHistory()
        {
            if(loading||applyingHistory)return;var current=CaptureEditState();if(current==null)return;if(editBaseline==null){editBaseline=current;return;}
            if(XNode.DeepEquals(current.Xml,editBaseline.Xml))return;
            var changed=current.Xml.Elements().FirstOrDefault(e=>!XNode.DeepEquals(e,editBaseline.Xml.Element(e.Name)));
            string name=changed==null?Ui.Text("Изменение","Change"):changed.Name=="editor"?"Carcols":changed.Name=="variations"?"Carvariations":changed.Name=="wheelSettings"?Ui.Text("Пак колёс","Wheel pack"):changed.Name=="stance"?Ui.Text("Подвеска","Suspension"):Ui.Text("Цвета","Colors");
            if(changed!=null){var before=editBaseline.Xml.Element(changed.Name);var oldLeaves=before==null?new XElement[0]:before.Descendants().Where(e=>!e.HasElements).ToArray();var leaves=changed.Descendants().Where(e=>!e.HasElements).ToArray();for(int i=0;i<leaves.Length;i++)if(i>=oldLeaves.Length||!XNode.DeepEquals(leaves[i],oldLeaves[i])){name+=" · "+leaves[i].Name.LocalName;break;}}
            object typing=Keyboard.FocusedElement is TextBox?Keyboard.FocusedElement:null;var now=DateTime.UtcNow;
            if(editCursor<editSteps.Count)editSteps.RemoveRange(editCursor,editSteps.Count-editCursor);
            if(typing!=null&&typing==historyTyping&&now-historyTime<TimeSpan.FromSeconds(1)&&editCursor>0){editSteps[editCursor-1].After=current;editSteps[editCursor-1].Time=now;}
            else{editSteps.Add(new EditStep{Before=editBaseline,After=current,Name=name,Time=now});if(editSteps.Count>20)editSteps.RemoveAt(0);editCursor=editSteps.Count;}
            historyTyping=typing;historyTime=now;editBaseline=current;
        }
        async Task ApplyEditState(EditState state)
        {
            foreach(var fit in state.Xml.Element("wheelSettings").Elements("fit"))
                foreach(string original in new[]{(string)fit.Attribute("asset")}.Concat(fit.Elements("texture").Select(item=>item.Value)))
                {string path;path=original!=null&&state.Origins.TryGetValue(original,out path)?path:original;if(!File.Exists(path))throw new InvalidDataException(Ui.Text("Файл колеса для отмены/повтора недоступен: ","Wheel file for undo/redo is unavailable: ")+original);}
            var previous=CaptureEditState();applyingHistory=true;bool enabled=IsEnabled;IsEnabled=false;
            try
            {
                Exception failure=null;try{await RestoreEditState(state);}catch(Exception error){failure=error;}
                if(failure!=null)
                {
                    Exception rollbackFailure=null;try{await RestoreEditState(previous);}catch(Exception rollback){rollbackFailure=rollback;}
                    if(rollbackFailure!=null)throw new AggregateException(Ui.Text("Не удалось полностью восстановить состояние редактора.","Could not fully restore the editor state."),failure,rollbackFailure);
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                }
            }
            finally{applyingHistory=false;IsEnabled=enabled;}
        }
        async Task RestoreEditState(EditState state)
        {
                var previous=CaptureEditState();
                if(!XNode.DeepEquals(previous.Xml.Element("editor"),state.Xml.Element("editor")))
                {
                    foreach(var choice in tuningChoices.Values)SetTuningCheck(choice.Part,false);tuningChoices.Clear();
                    string folder=StudioPaths.Setting("undo");Directory.CreateDirectory(folder);tuningEditor.RestoreUndoProject(new XElement(state.Xml.Element("editor")),state.CarcolsBase,state.Parts,folder);tuningEditor.ComparisonSource=state.CarcolsComparison;UpdateTuningTree();
                }
                foreach(var choice in tuningChoices.Values.ToArray())SetTuningCheck(choice.Part,false);tuningChoices.Clear();
                foreach(var item in state.Xml.Element("active").Elements("part")){int index=(int)item;if(index>=0&&index<tuningEditor.PreviewParts.Length)SetTuningPart(tuningEditor.PreviewParts[index],true);}
                var data=EnsureVehicleMetadata();data.OriginalVariations=state.VariationComparison;data.Variations=new XDocument(new XElement(state.Xml.Element("variations").Elements().Single()));data.Lights=new XElement(state.Xml.Element("Lights"));MetadataEdited(true);
                if(!XNode.DeepEquals(previous.Xml.Element("wheelSettings"),state.Xml.Element("wheelSettings"))){ResetWheelSettings();await RestoreWheelSettings(state.Xml,state.WheelModel,state.WheelTextures,state.Assets,state.Origins);wheelCatalogRevision++;wheelMetaRevision++;}
                RestoreStanceSettings(state.Xml.Element("stance"));foreach(var color in state.Xml.Element("colors").Elements("color")){int layer=(int)color.Attribute("layer");paintFields[layer].Text=color.Value;PaintFinish finish;if(Enum.TryParse((string)color.Attribute("finish"),out finish))SetPreviewFinish(layer,finish);}ApplyPaint();RefreshScene();RefreshCarcolsPreview();UpdateAreaCopies();editBaseline=CaptureEditState();historyTyping=null;
        }
        async void MoveEditHistory(int direction)
        {
            if (TutorialActive) return;
            if(applyingHistory||loading||!CommitMetadataEdits()||!CommitWheelEdits())return;var input=Keyboard.FocusedElement as TextBox;if(input!=null){var binding=input.GetBindingExpression(TextBox.TextProperty);if(binding!=null)binding.UpdateSource();}RecordEditHistory();int target=editCursor+direction;if(target<0||target>editSteps.Count)return;
            try{await ApplyEditState(direction<0?editSteps[target].Before:editSteps[editCursor].After);editCursor=target;}catch(Exception ex){MessageBox.Show(this,ex.Message,Ui.Text("История изменений","Edit history"));}
        }
        void AddEditMenu(Menu menu)
        {
            var edit=AddMenu(menu,Ui.Text("Правка","Edit"));var undo=AddMenu(edit,Ui.Text("Отменить","Undo"),()=>MoveEditHistory(-1));undo.InputGestureText="Ctrl+Z";
            tutorialAnchors["edit"] = edit;
            var redo=AddMenu(edit,Ui.Text("Повторить","Redo"),()=>MoveEditHistory(1));redo.InputGestureText="Ctrl+Shift+Z";
            var list=AddMenu(edit,Ui.Text("История изменений · 20 действий","Edit history · 20 actions"));
            edit.SubmenuOpened+=(s,e)=>{if(!Object.ReferenceEquals(e.OriginalSource,edit)||applyingHistory)return;RecordEditHistory();undo.IsEnabled=editCursor>0;redo.IsEnabled=editCursor<editSteps.Count;list.Items.Clear();for(int i=editSteps.Count-1;i>=0;i--){var step=editSteps[i];var row=new MenuItem{Header=(i<editCursor?"● ":"○ ")+step.Name,ToolTip=step.Time.ToLocalTime().ToString("HH:mm:ss"),IsEnabled=false};list.Items.Add(row);}if(list.Items.Count==0)list.Items.Add(new MenuItem{Header=Ui.Text("Пока нет изменений","No changes yet"),IsEnabled=false});};
            AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler((s,e)=>EnsureEditBaseline()),true);
            AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler((s,e)=>{if(TutorialActive)return;EnsureEditBaseline();if((Keyboard.Modifiers&ModifierKeys.Control)!=0&&e.Key==Key.Z){var field=Keyboard.FocusedElement as TextBox;if(field!=null&&paintFields.Values.Contains(field)&&!ValidHistoryPaint(field.Text)&&field.CanUndo&&(Keyboard.Modifiers&ModifierKeys.Shift)==0){field.Undo();e.Handled=true;return;}MoveEditHistory((Keyboard.Modifiers&ModifierKeys.Shift)!=0?1:-1);e.Handled=true;}}),true);
        }
    }
    sealed partial class TuningEditor
    {
        XDocument historyDocument;string historyDocumentId;
        internal XElement CaptureUndoProject(out XDocument source)
        {
            source=imported;if(!Object.ReferenceEquals(historyDocument,source)||historyDocumentId==null){historyDocument=source;historyDocumentId=Guid.NewGuid().ToString("N");}
            ushort id;UInt16.TryParse(kitId.Text,out id);
            return new XElement("editor",new XAttribute("id",kitId.Text),new XAttribute("name",kitName.Text),new XAttribute("source",historyDocumentId),new XAttribute("kitIndex",importedKit==null?-1:importedKit.ElementsBeforeSelf().Count()),new XAttribute("exportVariations",KitSettingsModified),new XAttribute("variationKit",kitVariationSourceName??""),new XElement("CVehicleModelInfoVarGlobal",new XElement("Kits",BuildEditedKit(id,kitName.Text,true))));
        }
        internal void RestoreUndoProject(XElement state,XDocument source,string[] paths,string folder)
        {
            var result=source==null?new XDocument(new XElement("CVehicleModelInfoVarGlobal",new XElement("Kits"))):new XDocument(source);
            var kits=result.Root.Element("Kits");if(kits==null){kits=new XElement("Kits");result.Root.Add(kits);}var replacement=new XElement(state.Element("CVehicleModelInfoVarGlobal").Element("Kits").Element("Item"));int index=(int?)state.Attribute("kitIndex")??-1;
            var old=index>=0?kits.Elements().ElementAtOrDefault(index):null;if(old==null)kits.Add(replacement);else old.ReplaceWith(replacement);
            var restored=new XElement(state);restored.Element("CVehicleModelInfoVarGlobal").ReplaceWith(new XElement(result.Root));RestoreProject(restored,paths,folder);historyDocument=imported;historyDocumentId=(string)state.Attribute("source");
        }
    }
}
