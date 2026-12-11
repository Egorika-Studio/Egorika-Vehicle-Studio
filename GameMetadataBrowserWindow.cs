using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SentinelViewer
{
    sealed class GameMetadataBrowser : Window
    {
        readonly Viewer host;
        readonly GameMetadataSearchIndex index;
        readonly ComboBox kind;
        readonly TextBox search, preview;
        readonly ListBox results;
        readonly TextBlock status, selectedName, selectedSource, hint;
        readonly Button apply, saveRecord, more;
        readonly Expander xml;
        readonly DispatcherTimer searchDelay;
        readonly Action targetChanged;
        GameMetadataSearchEntry[] entries = new GameMetadataSearchEntry[0];
        string[] errors = new string[0];
        XDocument document;
        GameMetadataSearchEntry current;
        CancellationTokenSource indexing, selection;
        int indexEpoch, selectionEpoch, completed, total;
        bool closed, applying, busy, filtering, targetRefreshPending, lastTargetReady;
        bool tutorialComet;
        internal bool TutorialCometSelected { get { var entry = results.SelectedItem as GameMetadataSearchEntry; return entry != null && (entry.Name ?? "").IndexOf("comet6", StringComparison.OrdinalIgnoreCase) >= 0; } }
        internal void UseTutorialComet() { tutorialComet = true; search.Text = "comet6"; FilterResults(); }
        static readonly Brush SecondaryText = new SolidColorBrush(Color.FromRgb(170,170,170));

        internal GameMetadataBrowser(Viewer host, GameTextures game, string initialKind)
        {
            this.host = host; index = game.MetadataSearchIndex();
            Owner = host; Title = Ui.Text("Данные meta из GTA V", "Metadata from GTA V");
            Width = 900; Height = 680; MinWidth = 640; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            StudioTheme.Apply(this);
            var root = new DockPanel { Margin = new Thickness(14) }; Content = root; Viewer.PrepareTutorialOwnedWindow(this);
            var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
            top.Children.Add(new TextBlock { Text = Ui.Text("Поиск по всем игровым архивам", "Search all game archives"), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,9) });
            var filters = new Grid(); filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); filters.ColumnDefinitions.Add(new ColumnDefinition()); filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.Children.Add(filters);
            kind = new ComboBox { Margin = new Thickness(0,0,8,0), MinHeight = 30, ToolTip = Ui.Text("Тип файла meta", "Metadata file type") };
            kind.Items.Add(new ComboBoxItem { Content = Ui.Text("Все типы meta", "All metadata types"), Tag = null });
            foreach(var name in VehiclePackExport.Types.Keys.OrderBy(value=>value)) kind.Items.Add(new ComboBoxItem { Content = name, Tag = name });
            AutomationProperties.SetName(kind, Ui.Text("Тип файла meta", "Metadata file type")); filters.Children.Add(kind);
            var input = new Grid(); Grid.SetColumn(input,1); filters.Children.Add(input);
            search = new TextBox { MinHeight = 30, Padding = new Thickness(7,3,7,3), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = Ui.Text("Поиск по имени, ID и полному пути архива. Ctrl+F — поиск.", "Search by name, ID and full archive path. Ctrl+F focuses search.") }; input.Children.Add(search);
            var placeholder = new TextBlock { Text = Ui.Text("Модель, название, ID или путь…", "Model, name, ID or path…"), Foreground = Brushes.Gray, Margin = new Thickness(9,0,5,0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }; input.Children.Add(placeholder);
            AutomationProperties.SetName(search, Ui.Text("Поиск meta во всех архивах", "Search metadata in all archives"));
            Viewer.MarkTutorialAnchor(search, "tutorialSearch");
            var clear = ActionButton("×"); clear.ToolTip = Ui.Text("Очистить поиск", "Clear search"); clear.Width = 30; clear.Margin = new Thickness(5,0,0,0); Grid.SetColumn(clear,2); filters.Children.Add(clear); clear.Click += (s,e)=>{search.Clear(); search.Focus();};
            status = new TextBlock { Margin = new Thickness(1,7,0,7), TextWrapping = TextWrapping.Wrap, Foreground = SecondaryText }; top.Children.Add(status);

            var footer = new StackPanel(); DockPanel.SetDock(footer,Dock.Bottom); root.Children.Add(footer);
            selectedName = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,10,0,2) }; footer.Children.Add(selectedName);
            selectedSource = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Foreground = SecondaryText }; footer.Children.Add(selectedSource);
            hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,5,0,5), Foreground = SecondaryText }; footer.Children.Add(hint);
            preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), FontSize = 11, Height = 170, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            xml = new Expander { Header = Ui.Text("Посмотреть XML", "View XML"), Content = preview, Margin = new Thickness(0,2,0,8) }; footer.Children.Add(xml);
            xml.Expanded += (s,e)=>{FitPreview();UpdatePreview();}; xml.Collapsed += (s,e)=>preview.Clear();
            SizeChanged += (s,e)=>{if(xml.IsExpanded)FitPreview();};
            var actions = new DockPanel(); footer.Children.Add(actions);
            var close = ActionButton(Ui.Text("Закрыть", "Close")); close.IsCancel = true; DockPanel.SetDock(close,Dock.Right); actions.Children.Add(close); close.Click += (s,e)=>Close();
            apply = ActionButton(Ui.Text("Загрузить в редактор", "Load into editor")); apply.Background = StudioTheme.Header; DockPanel.SetDock(apply,Dock.Right); actions.Children.Add(apply);
            saveRecord = ActionButton(Ui.Text("Сохранить запись…", "Save record…")); DockPanel.SetDock(saveRecord,Dock.Left); actions.Children.Add(saveRecord);
            more = ActionButton("···"); more.Width = 34; more.ToolTip = Ui.Text("Сохранение всего файла и ошибки чтения", "Save the whole file and inspect read errors"); actions.Children.Add(more); more.HorizontalAlignment = HorizontalAlignment.Left;
            more.Click += (s,e)=>
            {
                var menu = StudioTheme.PopupMenu(more);
                var save = new MenuItem { Header = Ui.Text("Сохранить весь файл…", "Save entire file…"), IsEnabled = document != null }; save.Click += (a,b)=>Save(false); menu.Items.Add(save);
                var failures = new MenuItem { Header = Ui.Text("Ошибки чтения", "Read errors") + " (" + errors.Length + ")", IsEnabled = errors.Length > 0 };
                failures.Click += (a,b)=>ShowErrors(); menu.Items.Add(failures); more.ContextMenu = menu; menu.IsOpen = true;
            };
            results = new ListBox { HorizontalContentAlignment = HorizontalAlignment.Stretch, ItemTemplate = ResultTemplate(), BorderThickness = new Thickness(1), ToolTip = Ui.Text("Каждая строка — отдельная запись из указанного архива. Совпадающие имена из разных источников показаны отдельно.", "Each row is a record from its shown archive. Matching names from different sources remain separate.") };
            VirtualizingStackPanel.SetIsVirtualizing(results,true); VirtualizingStackPanel.SetVirtualizationMode(results, VirtualizationMode.Recycling); ScrollViewer.SetHorizontalScrollBarVisibility(results,ScrollBarVisibility.Disabled); root.Children.Add(results);
            searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) }; searchDelay.Tick += (s,e)=>{searchDelay.Stop(); FilterResults();};
            search.TextChanged += (s,e)=>{placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; searchDelay.Stop(); searchDelay.Start();};
            kind.SelectionChanged += async (s,e)=>await ReloadIndex();
            results.SelectionChanged += async (s,e)=>{if(!filtering)await SelectResult();};
            apply.Click += (s,e)=>Apply(); saveRecord.Click += (s,e)=>Save(true);
            Activated += (s,e)=>UpdateButtons();
            targetChanged=()=>
            {
                if(closed||targetRefreshPending)return;targetRefreshPending=true;
                Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(()=>{targetRefreshPending=false;if(!closed&&host.CanImportGameMetadata!=lastTargetReady)UpdateButtons();}));
            };
            host.MetadataImportTargetChanged+=targetChanged;
            PreviewKeyDown += (s,e)=>{if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}};
            Closed += (s,e)=>{closed=true;host.MetadataImportTargetChanged-=targetChanged;indexEpoch++;selectionEpoch++;searchDelay.Stop();if(indexing!=null)indexing.Cancel();if(selection!=null)selection.Cancel();};
            Loaded += (s,e)=>search.Focus();
            kind.SelectedItem = kind.Items.Cast<ComboBoxItem>().FirstOrDefault(item=>(string)item.Tag==initialKind) ?? kind.Items[0]; UpdateButtons();
        }

        static Button ActionButton(string text) { return new Button { Content = text, Margin = new Thickness(0,2,6,0), Padding = new Thickness(10,5,10,5), MinHeight = 30 }; }
        static DataTemplate ResultTemplate()
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel)); panel.SetValue(FrameworkElement.MarginProperty,new Thickness(7,5,7,5));
            var name = new FrameworkElementFactory(typeof(TextBlock)); name.SetBinding(TextBlock.TextProperty,new Binding("Name")); name.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold); name.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis); panel.AppendChild(name);
            var detail = new FrameworkElementFactory(typeof(TextBlock)); detail.SetBinding(TextBlock.TextProperty,new Binding("Detail")); detail.SetValue(TextBlock.ForegroundProperty,SecondaryText); detail.SetValue(TextBlock.FontSizeProperty,11.0); detail.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis); panel.AppendChild(detail);
            panel.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Source")); return new DataTemplate { VisualTree = panel };
        }

        async Task ReloadIndex()
        {
            if(closed)return;
            if(indexing!=null)indexing.Cancel(); var source = new CancellationTokenSource(); indexing = source; int request = ++indexEpoch;
            string type = (string)((ComboBoxItem)kind.SelectedItem).Tag;
            entries = new GameMetadataSearchEntry[0]; errors = new string[0]; completed = 0; total = index.SourceCount(type); busy = true; FilterResults();
            var progress = new Progress<GameMetadataSearchBatch>(batch=>{if(!closed&&request==indexEpoch){AcceptBatch(batch);}});
            try
            {
                var batch = await Task.Run(()=>index.Build(type,source.Token, value=>((IProgress<GameMetadataSearchBatch>)progress).Report(value)));
                if(!closed&&request==indexEpoch){AcceptBatch(batch);busy=false;UpdateStatus();}
            }
            catch(OperationCanceledException) { }
            catch(Exception ex) { if(!closed&&request==indexEpoch){busy=false;status.Text=ex.Message;} }
            finally { if(indexing==source)indexing=null;source.Dispose(); }
        }
        void AcceptBatch(GameMetadataSearchBatch batch) { entries=batch.Entries;errors=batch.Errors;completed=batch.Completed;total=batch.Total;FilterResults(); }
        void FilterResults()
        {
            var selected = results.SelectedItem as GameMetadataSearchEntry;
            filtering=true;
            try
            {
                string[] tokens=search.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                results.ItemsSource = entries.Where(entry=>entry.MatchesTokens(tokens)).OrderBy(entry=>tokens.All(token=>entry.Name.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0)?0:1).ThenBy(entry=>entry.Name,StringComparer.OrdinalIgnoreCase).ThenBy(entry=>entry.Source,StringComparer.OrdinalIgnoreCase).ToArray();
                var example = tutorialComet ? results.Items.Cast<GameMetadataSearchEntry>().FirstOrDefault(item => String.Equals(item.Name, "comet6", StringComparison.OrdinalIgnoreCase)) ??
                    results.Items.Cast<GameMetadataSearchEntry>().FirstOrDefault(item => (item.Name ?? "").IndexOf("comet6", StringComparison.OrdinalIgnoreCase) >= 0) : null;
                if(example!=null)results.SelectedItem=example;
                else if(selected!=null&&results.Items.Contains(selected))results.SelectedItem=selected;
                else results.SelectedIndex=results.Items.Count>0?0:-1;
            }
            finally{filtering=false;}
            SelectFilteredResult();
            UpdateStatus();
        }
        async void SelectFilteredResult(){await SelectResult();}
        void UpdateStatus()
        {
            status.Text = (busy ? Ui.Text("Чтение архивов:", "Reading archives:")+" " + completed + "/" + total + " · " : "") + Ui.Text("Найдено записей:", "Records found:")+" " + results.Items.Count + " · " + Ui.Text("Поиск во всех источниках", "Searching all sources") + (errors.Length == 0 ? "" : " · " + Ui.Text("ошибок чтения:", "read errors:")+" " + errors.Length);
        }
        async Task SelectResult()
        {
            var chosen = results.SelectedItem as GameMetadataSearchEntry;
            if(chosen==current&&(document!=null||selection!=null))return;
            if(selection!=null)selection.Cancel();var source=new CancellationTokenSource();selection=source;int request=++selectionEpoch;
            current=chosen;document=null;preview.Clear();selectedName.Text=chosen==null?"":chosen.Name;selectedSource.Text=chosen==null?"":chosen.Source;selectedSource.ToolTip=selectedSource.Text;UpdateButtons();
            if(chosen==null){if(selection==source)selection=null;source.Dispose();return;}
            try
            {
                var loaded=await Task.Run(()=>index.Read(chosen.File,source.Token));
                if(closed||request!=selectionEpoch)return;
                if(chosen.Record!=null)
                {
                    var actual=GameMetadataSelection.Records(loaded,chosen.Kind).FirstOrDefault(record=>record.Section==chosen.Record.Section&&record.Index==chosen.Record.Index);
                    if(actual==null||actual.Name!=chosen.Name)throw new InvalidDataException(Ui.Text("Содержимое архива изменилось. Подключите игровые архивы заново.","The archive contents changed. Reconnect the game archives."));
                }
                document=loaded;UpdatePreview();UpdateButtons();
            }
            catch(OperationCanceledException) { }
            catch(Exception ex) { if(!closed&&request==selectionEpoch){hint.Text=ex.Message;UpdateButtons(false);} }
            finally { if(selection==source)selection=null;source.Dispose(); }
        }
        void FitPreview(){preview.Height=Math.Max(65,Math.Min(170,(ActualHeight-350)*.55));}
        void UpdatePreview() { preview.Text=xml.IsExpanded&&document!=null&&current!=null?(current.Record==null?document.ToString():GameMetadataSelection.Entry(document,current.Record).ToString()):""; }
        void UpdateButtons(bool updateHint=true)
        {
            lastTargetReady=host.CanImportGameMetadata;
            bool ready=document!=null&&current!=null;
            bool editable=ready&&GameMetadataSelection.Editable(current.Kind,current.Record);
            apply.IsEnabled=!applying&&editable&&host.CanImportGameMetadata;
            saveRecord.IsEnabled=ready;
            saveRecord.Content=current!=null&&current.Record==null?Ui.Text("Сохранить файл…","Save file…"):Ui.Text("Сохранить запись…","Save record…");
            xml.IsEnabled=ready;
            apply.ToolTip=Ui.Text("Заменяет данные текущего редактора после подтверждения. Требуется открытый автомобиль.","Replaces current editor data after confirmation. An open vehicle is required.");
            saveRecord.ToolTip=Ui.Text("Запись сохраняется вместе с необходимыми зависимостями. Категории колёс и фрагменты layouts сохраняются целым файлом.","Includes required dependencies. Wheel categories and layout fragments are saved as the whole file.");
            if(updateHint)hint.Text=!ready?Ui.Text("Выберите запись. Игровые архивы доступны только для чтения.","Select a record. Game archives are read-only."):editable?host.CanImportGameMetadata?Ui.Text("Можно загрузить в текущий редактор или сохранить отдельным файлом.","Load into the current editor or save a separate file."):Ui.Text("Чтобы загрузить запись в редактор, откройте автомобиль. Сохранение копии доступно сейчас.","Open a vehicle to load this into an editor. Saving a copy is available now."):Ui.Text("Эта запись доступна для просмотра и сохранения копии.","This record can be inspected and saved as a copy.");
        }
        void Apply()
        {
            if(!apply.IsEnabled||document==null||current==null||applying)return;applying=true;UpdateButtons();
            try { if(host.ApplyGameMetadata(current.File,document,current.Record))hint.Text=Ui.Text("Запись загружена в редактор.","Record loaded into the editor."); }
            catch(Exception ex){hint.Text=ex.Message;}
            finally{applying=false;UpdateButtons(false);}
        }
        void ShowErrors()
        {
            var window=new Window{Owner=this,Title=Ui.Text("Ошибки чтения", "Read errors"),Width=760,Height=400,WindowStartupLocation=WindowStartupLocation.CenterOwner};StudioTheme.Apply(window);
            window.Content=new TextBox{Text=String.Join(Environment.NewLine+Environment.NewLine,errors),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(10)};window.Show();
        }
        void Save(bool selected)
        {
            if(document==null||current==null)return;
            // Capture the exact source before the native dialog pumps selection/index callbacks.
            var chosen=current;var loaded=document;
            var picker=new SaveFileDialog{Filter="GTA V (*.meta)|*.meta",FileName=chosen.Kind};if(picker.ShowDialog(this)!=true)return;
            string temporary=picker.FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{var exported=GameMetadataSelection.Export(loaded,chosen.Kind,selected?chosen.Record:null);using(var output=File.Create(temporary))TuningEditor.WriteCarcols(exported,output);ProjectStorage.Commit(temporary,picker.FileName);hint.Text=Ui.Text("Сохранено:","Saved:")+" "+picker.FileName;}
            catch(Exception ex){hint.Text=ex.Message;}
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
    }
}
