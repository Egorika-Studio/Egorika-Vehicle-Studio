using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using DX = SharpDX;

namespace SentinelViewer
{
    sealed partial class Vehicle
    {
        internal Matrix3D BoneOrientation(int tag, string level)
        {
            var fragment = level != null && level.StartsWith("_hi.yft", StringComparison.Ordinal) && highFragment != null ? highFragment : baseFragment;
            var skeleton = fragment == null || fragment.Drawable == null ? null : fragment.Drawable.Skeleton;
            var bone = skeleton == null || skeleton.Bones == null || skeleton.Bones.Items == null ? null : skeleton.Bones.Items.FirstOrDefault(item => item.Tag == tag);
            if (bone == null) return Matrix3D.Identity;
            var m = BoneMatrix(skeleton, bone.Index);
            var x = new Vector3D(m.M11, m.M12, m.M13); var y = new Vector3D(m.M21, m.M22, m.M23); var z = new Vector3D(m.M31, m.M32, m.M33);
            if (x.LengthSquared < 1e-8 || y.LengthSquared < 1e-8 || z.LengthSquared < 1e-8) return Matrix3D.Identity;
            x.Normalize(); y.Normalize(); z.Normalize();
            return new Matrix3D(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1);
        }
    }

    sealed partial class Viewer
    {
        readonly CheckBox showCharacter = new CheckBox { Content = Ui.Text("Персонаж / посадка", "Character / seating") };
        string characterSeat,characterPed=GamePedPose.PedName;
        readonly System.Collections.Generic.HashSet<string> characterSeats=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool characterSeatsInitialized;
        Model3DGroup characterPreview;
        string characterPreviewKey;
        Vehicle characterVehicle;
        string[] CharacterSeats()
        {
            return vehicle==null?new string[0]:vehicle.Bones.Values.Select(b=>b.Name).Where(n=>n!=null&&n.StartsWith("seat_",StringComparison.OrdinalIgnoreCase)&&!n.EndsWith("_dummy",StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n=>n.Equals("seat_dside_f",StringComparison.OrdinalIgnoreCase)?0:1).ThenBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();
        }
        void NormalizeCharacterSeats()
        {
            var choices=CharacterSeats();characterSeats.RemoveWhere(n=>!choices.Contains(n,StringComparer.OrdinalIgnoreCase));
            if(!characterSeatsInitialized&&choices.Length>0){characterSeats.Add(choices.FirstOrDefault(n=>n.Equals(characterSeat,StringComparison.OrdinalIgnoreCase))??choices[0]);characterSeatsInitialized=true;}
            characterSeat=choices.FirstOrDefault(n=>characterSeats.Contains(n));
        }
        FrameworkElement CharacterOverlayControls()
        {
            var root=new StackPanel{Margin=new Thickness(0,7,0,0)};root.Children.Add(showCharacter);
            showCharacter.ToolTip=Ui.Text("Персонаж из GTA V. Поза sit выбирается через layout автомобиля и данные сиденья.","GTA V character. The sit pose follows the vehicle layout and seat metadata.");
            var body=new StackPanel{Margin=new Thickness(12,3,0,0)};root.Children.Add(body);
            var gender=new ComboBox{ItemsSource=new[]{Ui.Text("Мужчина","Male"),Ui.Text("Женщина","Female")},MinWidth=190};body.Children.Add(gender);
            var seats=new ListBox{SelectionMode=SelectionMode.Multiple,MaxHeight=130,MinWidth=190,Background=StudioTheme.Panel,Foreground=Brushes.WhiteSmoke,BorderThickness=new Thickness(0),ToolTip=Ui.Text("Выберите одно или несколько сидений","Select one or more seats")};
            var seatStyle=new Style(typeof(ListBoxItem));seatStyle.Setters.Add(new Setter(Control.ForegroundProperty,Brushes.WhiteSmoke));seatStyle.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));seatStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5,3,5,3)));
            var frame=new FrameworkElementFactory(typeof(Border));frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));frame.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));var label=new FrameworkElementFactory(typeof(ContentPresenter));frame.AppendChild(label);seatStyle.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(ListBoxItem)){VisualTree=frame}));
            var selected=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BackgroundProperty,new SolidColorBrush(Color.FromRgb(49,86,118))));seatStyle.Triggers.Add(selected);seats.ItemContainerStyle=seatStyle;body.Children.Add(seats);
            var note=new TextBlock{Text=Ui.Text("В модели нет костей сидений.","This model has no seat bones."),Foreground=Brushes.Gray,TextWrapping=TextWrapping.Wrap};body.Children.Add(note);bool updating=false;
            Action update=()=>{updating=true;NormalizeCharacterSeats();var choices=CharacterSeats();seats.ItemsSource=choices;foreach(var seat in choices.Where(characterSeats.Contains))seats.SelectedItems.Add(seat);gender.SelectedIndex=characterPed==GamePedPose.FemalePed?1:0;note.Visibility=choices.Length==0?Visibility.Visible:Visibility.Collapsed;body.IsEnabled=showCharacter.IsChecked==true&&choices.Length>0;body.Visibility=showCharacter.IsChecked==true?Visibility.Visible:Visibility.Collapsed;seats.Visibility=choices.Length>0?Visibility.Visible:Visibility.Collapsed;updating=false;};
            root.Loaded+=(s,e)=>update();
            seats.SelectionChanged+=(s,e)=>{if(updating)return;characterSeatsInitialized=true;characterSeats.Clear();foreach(string seat in seats.SelectedItems)characterSeats.Add(seat);characterSeat=characterSeats.FirstOrDefault();UpdateCharacterPreview();};
            gender.SelectionChanged+=(s,e)=>{if(updating)return;characterPed=gender.SelectedIndex==1?GamePedPose.FemalePed:GamePedPose.PedName;characterFailedKey=null;characterFailedKeys.Clear();characterPreviewKey=null;UpdateCharacterPreview();};
            showCharacter.Checked+=(s,e)=>{characterFailedKey=null;characterFailedKeys.Clear();update();UpdateCharacterPreview();};showCharacter.Unchecked+=(s,e)=>{SeatingStatus("");update();UpdateCharacterPreview();};
            characterStatusLabel=new TextBlock{Text=characterStatus,TextWrapping=TextWrapping.Wrap,MaxWidth=300,Margin=new Thickness(0,5,0,0),Foreground=Brushes.Gray};root.Children.Add(characterStatusLabel);return root;
        }
        string CharacterKey(string seat){return currentNormal+"|"+seat+"|"+characterPed;}
        XElement CaptureCharacter()
        {
            var definitions=characterPoses.Where(pair=>characterSeats.Any(seat=>pair.Key==CharacterKey(seat))).Select(pair=>pair.Value.Definition).GroupBy(d=>d.Seat,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToArray();
            if(definitions.Length==0&&characterSavedDefinition!=null)definitions=new[]{characterSavedDefinition};
            return new XElement("character",new XAttribute("enabled",showCharacter.IsChecked==true),new XAttribute("ped",characterPed),new XAttribute("seat",characterSeat??""),new XElement("seats",characterSeats.OrderBy(n=>n).Select(n=>new XElement("seat",n))),definitions.Select(d=>d.Xml()));
        }
        void RestoreCharacter(XElement node)
        {
            characterEpoch++;characterFailedKeys.Clear();showCharacter.IsChecked=false;characterSeat=node==null?null:(string)node.Attribute("seat");characterPed=node!=null&&(string)node.Attribute("ped")==GamePedPose.FemalePed?GamePedPose.FemalePed:GamePedPose.PedName;
            projectCharacterPed=characterPed;characterSeats.Clear();characterSeatsInitialized=node!=null&&node.Element("seats")!=null;
            if(characterSeatsInitialized)foreach(var seat in node.Element("seats").Elements("seat"))characterSeats.Add(seat.Value);
            else if(!String.IsNullOrEmpty(characterSeat)){characterSeats.Add(characterSeat);characterSeatsInitialized=true;}
            characterSavedDefinitions.Clear();if(node!=null)foreach(var record in node.Elements("gameSeat")){var definition=GameSeatDefinition.Read(record);if(definition!=null&&!String.IsNullOrEmpty(definition.Seat))characterSavedDefinitions[definition.Seat]=definition;}
            characterSavedDefinition=GameSeatDefinition.Read(node==null?null:node.Element("gameSeat"));showCharacter.IsChecked=node!=null&&(bool?)node.Attribute("enabled")==true;characterPreviewKey=null;UpdateCharacterPreview();
        }
        void UpdateCharacterPreview()
        {
            if(characterPreview!=null)scene.Children.Remove(characterPreview);
            if(showCharacter.IsChecked!=true||vehicle==null||levels.SelectedItem==null||IsIsolated){characterPreview=null;characterPreviewKey=null;characterVehicle=null;return;}
            NormalizeCharacterSeats();string level=(string)levels.SelectedItem;EnsureStanceBounds();var result=new Model3DGroup();var key=new System.Text.StringBuilder(characterPed+"|"+level+"|"+characterEpoch);string missing=null;
            foreach(string seat in CharacterSeats().Where(characterSeats.Contains))
            {
                int tag=vehicle.Bones.First(pair=>pair.Value.Name.Equals(seat,StringComparison.OrdinalIgnoreCase)).Key;if(IsBoneHidden(tag))continue;
                string dataKey=CharacterKey(seat);GamePedPose pose;if(!characterPoses.TryGetValue(dataKey,out pose)){if(!characterFailedKeys.Contains(dataKey)&&missing==null)missing=seat;continue;}
                characterPose=pose;characterResolvedKey=dataKey;var origin=vehicle.BonePosition(tag,level)+new Vector3D(0,0,suspensionHeight+stanceBodyLift);var transform=vehicle.BoneOrientation(tag,level);transform.Translate((Vector3D)origin);
                key.Append("|"+seat+"|"+origin.ToString(CultureInfo.InvariantCulture));var placed=new Model3DGroup{Transform=new MatrixTransform3D(transform)};placed.Children.Add(pose.Model);result.Children.Add(placed);
            }
            key.Append("|"+result.Children.Count);
            if(characterPreviewKey!=key.ToString()||characterVehicle!=vehicle){result.Freeze();characterPreview=result;characterPreviewKey=key.ToString();characterVehicle=vehicle;}
            if(characterPreview!=null&&characterPreview.Children.Count>0){int before=scene.Children.IndexOf(windows);if(before<0)scene.Children.Add(characterPreview);else scene.Children.Insert(before,characterPreview);}
            if(missing!=null&&!characterLoading)characterLoadTask=LoadCharacterPose(CharacterKey(missing),vehicle,missing);
        }
    }
}
