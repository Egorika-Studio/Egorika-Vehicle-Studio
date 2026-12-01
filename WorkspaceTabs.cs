using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    sealed partial class Viewer
    {
        sealed class WorkspaceLayout
        {
            internal string Id, Name;
            internal XElement Layout;
            internal string Role;
            internal WorkspaceRuntime Runtime;
        }

        sealed class WorkspaceRuntime
        {
            internal WorkspacePane[] Panes;
            internal AreaHost[] Hosts;
            internal AreaHost Main;
        }

        bool CachedWorkspaceEditor(FrameworkElement editor) { return workspaceLayouts.Any(item => item.Runtime != null && item.Runtime.Panes.Any(pane => pane.Content == editor || pane.Editors.Values.Contains(editor))); }

        void DisposeWorkspaceRuntime(WorkspaceLayout item)
        {
            if (item.Runtime == null) return;
            foreach (var host in item.Runtime.Hosts.Where(host => host.Window != null && !areaHosts.Contains(host))) { host.SuppressClose = true; host.Window.Close(); }
            item.Runtime = null;
        }

        void CloseCachedWorkspaces() { foreach (var item in workspaceLayouts) DisposeWorkspaceRuntime(item); }

        static XElement MetadataWorkspaceLayout(string editor, string preview)
        {
            var kinds = new[] { "viewport", "objects", editor, preview }; var ids = kinds.Select(kind => Guid.NewGuid().ToString("N")).ToArray();
            return new XElement("layout", new XAttribute("format", 2),
                kinds.Select((kind, index) => new XElement("pane", new XAttribute("id", ids[index]), new XAttribute("kind", kind), index)),
                new XElement("main", new XElement("split", new XAttribute("axis", "vertical"), new XAttribute("ratio", 0.72),
                    new XElement("split", new XAttribute("axis", "horizontal"), new XAttribute("ratio", 0.62), new XElement("area", new XAttribute("id", ids[0])), new XElement("area", new XAttribute("id", ids[2]))),
                    new XElement("split", new XAttribute("axis", "horizontal"), new XAttribute("ratio", 0.42), new XElement("area", new XAttribute("id", ids[1])), new XElement("area", new XAttribute("id", ids[3]))))));
        }

        void AddMetadataWorkspaces()
        {
            var carcols = workspaceLayouts.FirstOrDefault(item => item.Role == "carcols") ?? workspaceLayouts.FirstOrDefault(item => item.Name == "Preview" || item.Name == "Carcols");
            if (carcols != null) { carcols.Role = "carcols"; if (carcols.Name == "Preview") carcols.Name = "Carcols"; }
            foreach (string role in new[] { "carvariations" })
            {
                string name = "Carvariations";
                var existing = workspaceLayouts.FirstOrDefault(item => item.Role == role || item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) { existing.Role = role; continue; }
                if (workspaceLayouts.Count >= 32) continue;
                workspaceLayouts.Add(new WorkspaceLayout { Id = Guid.NewGuid().ToString("N"), Name = name, Role = role, Layout = MetadataWorkspaceLayout("variations", "variationsXml") });
            }
            var order = workspaceLayouts.OrderBy(item => item.Role == "carcols" ? 0 : item.Role == "carvariations" ? 1 : 2).ToArray();
            workspaceLayouts.Clear(); workspaceLayouts.AddRange(order);
            AddWheelPackWorkspace();
        }

        void AddWheelPackWorkspace()
        {
            if (workspaceLayouts.Any(item => item.Role == "wheelPacks") || workspaceLayouts.Count >= 32) return;
            var ids = new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N") };
            var layout = new XElement("layout", new XAttribute("format", 2),
                new XElement("pane", new XAttribute("id", ids[0]), new XAttribute("kind", "wheelEditor"), 0),
                new XElement("pane", new XAttribute("id", ids[1]), new XAttribute("kind", "wheelXml"), 1),
                new XElement("main", new XElement("split", new XAttribute("axis", "vertical"), new XAttribute("ratio", 0.77),
                    new XElement("area", new XAttribute("id", ids[0])), new XElement("area", new XAttribute("id", ids[1])))));
            string name = "Wheel packs"; int suffix = 2;
            while (workspaceLayouts.Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = "Wheel packs " + suffix++;
            workspaceLayouts.Insert(Math.Min(3, workspaceLayouts.Count), new WorkspaceLayout { Id = Guid.NewGuid().ToString("N"), Name = name, Role = "wheelPacks", Layout = layout });
        }

        readonly List<WorkspaceLayout> workspaceLayouts = new List<WorkspaceLayout>();
        readonly StackPanel workspaceTabs = new StackPanel { Orientation = Orientation.Horizontal };
        WorkspaceLayout activeWorkspace;
        bool changingWorkspace;

        FrameworkElement CreateWorkspaceTabs()
        {
            var scroll = new ScrollViewer { Content = workspaceTabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 1, 10, 0) };
            scroll.PreviewMouseWheel += (s, e) => { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; };
            return scroll;
        }

        void InitializeWorkspaceTabs()
        {
            activeWorkspace = new WorkspaceLayout { Id = Guid.NewGuid().ToString("N"), Name = "Carcols", Role = "carcols", Layout = CaptureAreaLayout() };
            workspaceLayouts.Add(activeWorkspace);
            AddMetadataWorkspaces();
            try
            {
                string path = StudioPaths.Setting("workspaces.xml");
                if (!Environment.GetCommandLineArgs().Contains("--check") && File.Exists(path))
                    using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) RestoreWorkspaceLibrary(XElement.Load(reader));
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Workspaces: " + ex.Message); }
            RefreshWorkspaceTabs();
            PreviewKeyDown += (s, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control || e.Key != Key.PageUp && e.Key != Key.PageDown || workspaceLayouts.Count < 2) return;
                var available=workspaceLayouts.ToArray();if(available.Length<2)return;
                int index = Array.IndexOf(available,activeWorkspace), step = e.Key == Key.PageDown ? 1 : -1;
                SwitchWorkspace(available[(index + step + available.Length) % available.Length]); e.Handled = true;
            };
        }

        void RefreshWorkspaceTabs()
        {
            workspaceTabs.Children.Clear();
            foreach (var item in workspaceLayouts)
            {
                var saved = item;
                var tab = new Button { Content = item.Name, Style = StudioTheme.ToolbarButtonStyle(), Height = 25, Padding = new Thickness(11, 2, 11, 2),
                    Margin = new Thickness(1, 0, 1, 0), ToolTip = item.Name + Ui.Text(" · двойной щелчок: переименовать · правый щелчок: меню", " · double-click: rename · right-click: menu") };
                if (item == activeWorkspace) tab.Background = StudioTheme.Header;
                tab.Click += (s, e) => SwitchWorkspace(saved);
                tab.MouseDoubleClick += (s, e) => { RenameWorkspace(saved); e.Handled = true; };
                tab.MouseRightButtonUp += (s, e) =>
                {
                    var menu = StudioTheme.PopupMenu(tab);
                    AddMenu(menu, Ui.Text("Переименовать…", "Rename…"), () => RenameWorkspace(saved));
                    AddMenu(menu, Ui.Text("Дублировать…", "Duplicate…"), () => CreateNamedWorkspace(saved));
                    AddMenu(menu, Ui.Text("Удалить рабочее пространство", "Delete workspace"), () => DeleteWorkspace(saved)).IsEnabled = workspaceLayouts.Count > 1;
                    tab.ContextMenu = menu; menu.IsOpen = true; e.Handled = true;
                };
                workspaceTabs.Children.Add(tab);
            }
            var add = AreaButton("+", Ui.Text("Создать рабочее пространство", "New workspace"), () => CreateNamedWorkspace(activeWorkspace));
            add.Content = StudioIcons.Image("Add", 14);
            add.Width = 25; add.Height = 25; workspaceTabs.Children.Add(add);
        }

        string WorkspaceNameDialog(string title, string initial, WorkspaceLayout except)
        {
            var dialog = new Window { Owner = this, Icon = Icon, Title = title, Width = 350, Height = 165, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            StudioTheme.Apply(dialog);
            var root = new DockPanel { Margin = new Thickness(14) }; dialog.Content = root;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
            var ok = Button(Ui.Text("Сохранить", "Save"), () => dialog.DialogResult = true); ok.IsDefault = true; actions.Children.Add(ok);
            var cancel = Button(Ui.Text("Отмена", "Cancel"), () => dialog.DialogResult = false); cancel.IsCancel = true; actions.Children.Add(cancel);
            var box = new TextBox { Text = initial, MaxLength = 40, Height = 27, VerticalContentAlignment = VerticalAlignment.Center };
            var warning = new TextBlock { Foreground = Brushes.Salmon, FontSize = 11, Margin = new Thickness(0, 4, 0, 4) };
            var fields = new StackPanel(); fields.Children.Add(box); fields.Children.Add(warning); root.Children.Add(fields);
            Action validate = () =>
            {
                string name = box.Text.Trim(); bool valid = name.Length > 0 && !name.Any(Char.IsControl) && !workspaceLayouts.Any(item => item != except && String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                ok.IsEnabled = valid; warning.Text = valid ? "" : Ui.Text("Введите уникальное название.", "Enter a unique name.");
            };
            box.TextChanged += (s, e) => validate(); validate();
            dialog.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return dialog.ShowDialog() == true ? box.Text.Trim() : null;
        }

        void CreateNamedWorkspace(WorkspaceLayout source)
        {
            if (source == null || workspaceLayouts.Count >= 32) return;
            string name = WorkspaceNameDialog(Ui.Text("Новое рабочее пространство", "New workspace"), source.Name + " copy", null);
            if (name != null) AddWorkspace(name, source);
        }

        WorkspaceLayout AddWorkspace(string name, WorkspaceLayout source)
        {
            if (workspaceLayouts.Count >= 32 || String.IsNullOrWhiteSpace(name) || name.Trim().Length > 40 || name.Any(Char.IsControl) || workspaceLayouts.Any(item => String.Equals(item.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Invalid workspace name.");
            if (source == activeWorkspace) source.Layout = CaptureAreaLayout();
            var created = new WorkspaceLayout { Id = Guid.NewGuid().ToString("N"), Name = name.Trim(), Layout = new XElement(source.Layout) };
            workspaceLayouts.Add(created); SwitchWorkspace(created); return created;
        }

        void RenameWorkspace(WorkspaceLayout item)
        {
            string name = WorkspaceNameDialog(Ui.Text("Переименовать рабочее пространство", "Rename workspace"), item.Name, item);
            if (name == null) return;
            SetWorkspaceName(item, name);
        }

        void SetWorkspaceName(WorkspaceLayout item, string name)
        {
            if (!workspaceLayouts.Contains(item) || String.IsNullOrWhiteSpace(name) || name.Trim().Length > 40 || name.Any(Char.IsControl) || workspaceLayouts.Any(value => value != item && String.Equals(value.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Invalid workspace name.");
            item.Name = name.Trim(); RefreshWorkspaceTabs(); PersistAreaLayout();
        }

        void DeleteWorkspace(WorkspaceLayout item)
        {
            if (workspaceLayouts.Count < 2 || !workspaceLayouts.Contains(item)) return;
            if (item == activeWorkspace) SwitchWorkspace(workspaceLayouts.First(value => value != item));
            if (item == activeWorkspace) return;
            workspaceLayouts.Remove(item); RefreshWorkspaceTabs(); PersistAreaLayout();
            DisposeWorkspaceRuntime(item);
        }

        void SwitchWorkspace(WorkspaceLayout item)
        {
            if (item == null || item == activeWorkspace || !workspaceLayouts.Contains(item) || changingWorkspace || item.Role=="lights") return;
            if (!CommitMetadataEdits()) return;
            var previous = activeWorkspace;
            if (previous != null)
            {
                previous.Layout = CaptureAreaLayout(); previous.Runtime = new WorkspaceRuntime { Panes = panes.ToArray(), Hosts = areaHosts.ToArray(), Main = mainAreaHost };
            }
            changingWorkspace = true;
            try
            {
                foreach (var pane in panes) { pane.Body.Content = null; pane.HeaderTools.Content = null; var parent = pane.Frame.Parent as Panel; if (parent != null) parent.Children.Remove(pane.Frame); }
                foreach (var host in areaHosts) { host.Canvas.Children.Clear(); if (host.Window != null && host.Window.IsVisible) host.Window.Hide(); }
                panes.Clear(); areaHosts.Clear(); floatingPanes.Clear(); areaDividers.Clear();
                if (item.Runtime != null)
                {
                    mainAreaHost = item.Runtime.Main; panes.AddRange(item.Runtime.Panes); areaHosts.AddRange(item.Runtime.Hosts);
                    floatingPanes.AddRange(areaHosts.Where(host => host.Window != null).Select(host => host.Window)); RenderAreas();
                    if (IsVisible) foreach (var window in floatingPanes) window.Show();
                }
                else { mainAreaHost = new AreaHost { Canvas = workspace }; areaHosts.Add(mainAreaHost); RestoreAreaLayout(new XElement(item.Layout)); }
                activeWorkspace = item;
            }
            finally { changingWorkspace = false; }
            RefreshWorkspaceTabs(); PersistAreaLayout();
        }

        XElement CaptureWorkspaceLibrary()
        {
            if (activeWorkspace != null) activeWorkspace.Layout = CaptureAreaLayout();
            return new XElement("workspaces", new XAttribute("format", 2), new XAttribute("wheelPacks", 1), new XAttribute("active", activeWorkspace == null ? "" : activeWorkspace.Id),
                workspaceLayouts.Select(item => new XElement("workspace", new XAttribute("id", item.Id), new XAttribute("name", item.Name), new XAttribute("role", item.Role ?? ""), new XElement(item.Layout))));
        }

        void RestoreWorkspaceLibrary(XElement xml)
        {
            if (xml == null || xml.Name != "workspaces" || ((int?)xml.Attribute("format") != 1 && (int?)xml.Attribute("format") != 2)) throw new InvalidDataException("Invalid workspaces file.");
            var list = xml.Elements("workspace").Select(item => new WorkspaceLayout { Id = (string)item.Attribute("id"), Name = (string)item.Attribute("name"), Role = (string)item.Attribute("role"), Layout = item.Element("layout") == null ? null : new XElement(item.Element("layout")) }).ToList();
            var ids = new HashSet<string>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (list.Count == 0 || list.Count > 32 || list.Any(item => String.IsNullOrWhiteSpace(item.Id) || item.Id.Length > 64 || !ids.Add(item.Id) || String.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 40 || item.Name.Any(Char.IsControl) || !names.Add(item.Name))) throw new InvalidDataException("Invalid or duplicate workspace.");
            foreach (var item in list) ValidateWorkspaceLayout(item.Layout);
            var selected = list.FirstOrDefault(item => item.Id == (string)xml.Attribute("active"));
            if (selected == null) throw new InvalidDataException("Invalid active workspace.");
            if (selected.Role == "lights")
            {
                selected=list.FirstOrDefault(item=>item.Role!="lights");
                if(selected==null)
                {
                    string name="Carcols";int number=2;while(list.Any(item=>item.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))name="Carcols "+number++;
                    selected=new WorkspaceLayout{Id=Guid.NewGuid().ToString("N"),Name=name,Role="carcols",Layout=MetadataWorkspaceLayout("tuning","xml")};list.Add(selected);
                }
            }
            list.RemoveAll(item => item.Role == "lights");
            changingWorkspace = true;
            try { CloseCachedWorkspaces(); RestoreAreaLayout(new XElement(selected.Layout)); workspaceLayouts.Clear(); workspaceLayouts.AddRange(list); activeWorkspace = selected; if ((int?)xml.Attribute("format") == 1) AddMetadataWorkspaces(); else if ((int?)xml.Attribute("wheelPacks") != 1) AddWheelPackWorkspace(); }
            finally { changingWorkspace = false; }
            RefreshWorkspaceTabs();
        }

        static void ValidateWorkspaceLayout(XElement xml)
        {
            if (xml == null || (int?)xml.Attribute("format") != 2) throw new InvalidDataException("Invalid workspace layout.");
            foreach (var pane in xml.Elements("pane")) pane.SetAttributeValue("kind", ReleaseFeatures.Editor((string)pane.Attribute("kind")));
            var records = xml.Elements("pane").ToArray(); var ids = new HashSet<string>(); var used = new HashSet<string>();
            if (records.Length == 0 || records.Length > 32 || records.Any(item => !AreaKinds.Contains((string)item.Attribute("kind")) || String.IsNullOrWhiteSpace((string)item.Attribute("id")) || !ids.Add((string)item.Attribute("id")))) throw new InvalidDataException("Invalid workspace areas.");
            foreach (var item in records) { int position; if (!Int32.TryParse(item.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out position) || position < 0 || position > 31) throw new InvalidDataException("Invalid area position."); }
            ReadAreaTree(xml.Element("main") == null ? null : xml.Element("main").Elements().SingleOrDefault(), ids, used);
            foreach (var window in xml.Elements("window"))
            {
                ReadAreaTree(window.Elements().SingleOrDefault(), ids, used);
                foreach (string key in new[] { "width", "height", "x", "y" })
                {
                    double number; var value = (string)window.Attribute(key);
                    if (value != null && (!Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) || Double.IsNaN(number) || Double.IsInfinity(number))) throw new InvalidDataException("Invalid window bounds.");
                }
            }
            if (!used.SetEquals(ids)) throw new InvalidDataException("Unplaced workspace area.");
        }

        void PersistWorkspaces()
        {
            if (activeWorkspace == null || changingWorkspace || Environment.GetCommandLineArgs().Contains("--check")) return;
            string path = StudioPaths.Setting("workspaces.xml"), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); CaptureWorkspaceLibrary().Save(temporary); if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Workspaces: " + ex.Message); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
