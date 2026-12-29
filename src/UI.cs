using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Runtime.InteropServices;

namespace ShiPing
{
    internal static class UI
    {
        public static bool Night { get; private set; }
        public static readonly FontFamily Font=new FontFamily("Segoe UI, Microsoft YaHei UI");
        public static Color ColorOf(string hex) {return (Color)ColorConverter.ConvertFromString(hex);}
        public static SolidColorBrush Paint(string hex)
        {
            var b=new SolidColorBrush(ColorOf(hex));b.Freeze();return b;
        }
        public static Brush Brush(string key){return (Brush)Application.Current.FindResource(key);}
        public static Style Style(string key){return (Style)Application.Current.FindResource(key);}
        public static T Read<T>(string file) where T:class
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
                return (T)XamlReader.Load(stream);
        }
        public static BitmapFrame Logo
        {
            get
            {
                using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("ShiPing.ico"))
                {
                    var f=new IconBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    var b=f.Frames[f.Frames.Count-1];b.Freeze();return b;
                }
            }
        }
        public static void Load(bool night)
        {
            var res=Read<ResourceDictionary>("Style.xaml");
            Application.Current.Resources=res;
            ChangeTheme(night);
        }
        public static LinearGradientBrush Linear(string a,string b)
        {
            var g=new LinearGradientBrush(ColorOf(a),ColorOf(b),new Point(0,0),new Point(1,0.55));
            g.Freeze();return g;
        }
        public static void ChangeTheme(bool night)
        {
            Night=night;
            var r=Application.Current.Resources;
            string[,] tokens={
                {"Ink","#EBF3F9","#19343B"},{"Quiet","#9CACBC","#58717B"},
                {"Green","#54E3C8","#00786E"},{"Pale","#193D42","#DDF4EE"},
                {"Panel","#151E2B","#FFFFFF"},{"Side","#121B28","#F7FAFB"},
                {"Bar","#182332","#FFFFFF"},{"Surface","#0E1622","#ECF2F4"},
                {"Card","#1C293A","#F2F6F7"},{"Rule","#293648","#DDE7EB"},
                {"Border","#35465A","#C8D7DC"},{"CheckOutline","#667F94","#89A1A9"},
                {"Hover","#12B9D9F5","#10065350"},{"Press","#27B6E2FF","#20005852"},
                {"PrimaryText","#082532","#FFFFFF"},{"DangerInk","#FF9198","#B52C39"},
                {"DangerHover","#24FF6B78","#18C93644"},{"DangerPress","#3DFF6B78","#2CC93644"},
                {"DangerBorder","#5C3540","#E6BDC1"},
                {"Dot","#243244","#D2DEE2"},{"Minor","#8194A7","#687F87"},
                {"Ghost","#27394A","#E7EFF0"},{"Selection","#1B3D46","#D8F3ED"},
                {"FocusLine","#307D7A","#77BEB1"},{"Notify","#E5FFF9","#15353E"},
                {"NotifyInk","#113C40","#FFFFFF"},{"Dim","#112131","#EAF4F5"}
            };
            for(int i=0;i<tokens.GetLength(0);i++) r[tokens[i,0]]=Paint(tokens[i,night?1:2]);
            r["PrimaryFill"]=night?Linear("#66ECC4","#63D2FA"):Linear("#007D6F","#007581");
            r["PrimaryHover"]=night?Linear("#7DFFD6","#7BDDFF"):Linear("#006F63","#006573");
            var tile=new DrawingGroup();
            tile.Children.Add(new GeometryDrawing((Brush)r["Surface"],null,new RectangleGeometry(new Rect(0,0,20,20))));
            tile.Children.Add(new GeometryDrawing((Brush)r["Dot"],null,new EllipseGeometry(new Point(10,10),0.82,0.82)));
            var mat=new DrawingBrush(tile){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,20,20)};
            mat.Freeze();r["Mat"]=mat;
            var halo=new RadialGradientBrush(ColorOf(night?"#29218489":"#4059DDC3"),ColorOf("#00000000"));
            halo.Freeze();r["Halo"]=halo;
        }
        // Icons share a 24-unit grid and a single stroke weight. The geometry is original.
        static readonly Dictionary<string,string> shapes=new Dictionary<string,string>{
            {"Video","M3,7 Q3,5 5,5 H13 Q15,5 15,7 V17 Q15,19 13,19 H5 Q3,19 3,17 Z M15,10 L21,6 V18 L15,14"},
            {"Record","M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12"},
            {"Stop","M6,5 H18 Q19,5 19,6 V18 Q19,19 18,19 H6 Q5,19 5,18 V6 Q5,5 6,5 Z"},
            {"Audio","M3,9 H7 L12,5 V19 L7,15 H3 Z M15,8 Q19,12 15,16 M18,5 Q25,12 18,19"},
            {"Silent","M3,9 H7 L12,5 V19 L7,15 H3 Z M16,9 L22,15 M22,9 L16,15"},
            {"Play","M6,4 L20,12 L6,20 Z"},
            {"Capture","M3,9 V5 Q3,3 5,3 H9 M15,3 H19 Q21,3 21,5 V9 M21,15 V19 Q21,21 19,21 H15 M9,21 H5 Q3,21 3,19 V15 M8,12 H16 M12,8 V16"},
            {"Arrow","M4,20 L19,5 M8,5 H19 V16"},
            {"Pen","M4,16 L15.8,4.2 Q17.7,2.4 19.5,4.1 L20.1,4.8 Q21.6,6.5 19.9,8.3 L8.1,20 L3,21 Z M13.5,6.6 L17.5,10.6 M4,16 L8,20"},
            {"Highlighter","M7,14 L16,3 L21,8 L11,18 Z M7,14 L4,18 L8,20 L11,18 M3,22 H20"},
            {"Box","M5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 V6 Q3,4 5,4 Z"},
            {"Oval","M21,12 A9,8.2 0 1 1 3,12 A9,8.2 0 1 1 21,12"},
            {"Text","M4,8 V4 H20 V8 M12,4 V20 M8,20 H16"},
            {"Number","M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M9.5,10 L12.3,8 V16 M10,16 H15"},
            {"Pixelate","M3,3 H9 V9 H3 Z M15,3 H21 V9 H15 Z M9,9 H15 V15 H9 Z M3,15 H9 V21 H3 Z M15,15 H21 V21 H15 Z"},
            {"Cover","M4,6 H20 Q21,6 21,8 V16 Q21,18 20,18 H4 Q3,18 3,16 V8 Q3,6 4,6 Z M4,12 H20 M4,9 H20 M4,15 H20"},
            {"Erase","M3.5,13 L13,3.5 Q14,2.5 15.2,3.5 L21,9 Q22,10 21,11 L11.5,20.5 H8 L3.5,16 Q2,14.5 3.5,13 Z M8,8.5 L16,16.5 M11,20.5 H21"},
            {"Crop","M6,2 V16 Q6,18 8,18 H22 M2,6 H16 Q18,6 18,8 V22 M15,9 L21,3"},
            {"Ocr","M3,8 V5 Q3,3 5,3 H8 M16,3 H19 Q21,3 21,5 V8 M21,16 V19 Q21,21 19,21 H16 M8,21 H5 Q3,21 3,19 V16 M7,9 H17 M7,12 H17 M7,15 H13"},
            {"Pan","M7.5,12 V6 Q7.5,3 10.5,4 V3.8 Q11,1 13.5,3 V5 Q16,3 16.8,6 V8 Q19,6.6 19.8,9 V14 C20,19 17,22 13,22 C10,22 8,20 6,17 L3.6,13 Q2,10 5,10.5 Z M10.5,4 V10 M13.5,5 V10 M16.8,8 V11"},
            {"Min","M5,12 H19"},{"Max","M5,5 H19 V19 H5 Z"},{"Restore","M5,8 H16 V19 H5 Z M8,8 V5 H19 V16 H16"},
            {"Close","M5,5 L19,19 M19,5 L5,19"},{"Down","M6,9 L12,15 L18,9"},{"Up","M6,15 L12,9 L18,15"},
            {"Send","M3,10 L21,3 L15,21 L11,14 Z M11,14 L21,3"},
            {"Copy","M8,8 H20 V21 H8 Z M15,5 V3 H3 V15 H5"},
            {"More","M4,12 h0.2 M12,12 h0.2 M20,12 h0.2"},
            {"Save","M3,15 V19 Q3,21 5,21 H19 Q21,21 21,19 V15 M12,3 V16 M7,11 L12,16 L17,11"},
            {"Undo","M4,11 H13 C20,11 21,15 21,19 M9,6 L4,11 L9,16"},
            {"Redo","M20,11 H11 C4,11 3,15 3,19 M15,6 L20,11 L15,16"},
            {"Reset","M5,10 A8,8 0 1 1 6,17 M5,4 V10 H11"},
            {"Trash","M3,6 H21 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17"},
            {"TrashHistory","M4,6 H20 M9,6 V3.5 H15 V6 M6,6 L7,20.5 H17 L18,6 M12,17 V10.5 M9.5,13 L12,10.5 L14.5,13"},
            {"Sun","M16.5,12 A4.5,4.5 0 1 1 7.5,12 A4.5,4.5 0 1 1 16.5,12 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5"},
            {"Moon","M20.5,14 A9,9 0 1 1 10,3 A7.6,7.6 0 0 0 20.5,14 Z"},
            {"Settings","M10,3 H14 L15,5.6 L17.5,7 L20,7 L22,10 L20.5,12 L20.5,14 L21.5,16 L19,19 L16.4,18.4 L14.5,19.5 L14,22 H10 L9,19.5 L7,18.4 L4.5,19 L2.5,16 L3.5,13.5 V11.5 L2.4,9 L4.8,6.3 L7.1,6.8 L9.3,5.5 Z M15.5,12.4 A3.5,3.5 0 1 1 8.5,12.4 A3.5,3.5 0 1 1 15.5,12.4"},
            {"Plus","M5,12 H19 M12,5 V19"},{"Minus","M5,12 H19"},
            {"Fit","M3,8 V4 H8 M16,4 H21 V8 M3,16 V20 H8 M16,20 H21 V16 M7,9 H17 V15 H7 Z"},
            {"Folder","M3,19 V5 H10 L13,8 H21 V19 Z M3,10 H21"},
            {"Check","M4,12 L9,17 L20,6"},{"Filter","M3,6 H21 M6,12 H18 M9,18 H15"},
            {"Clock","M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M12,7 V12 L15,14"},
            {"Photo","M3,4 H21 V20 H3 Z M3,17 L9,11 L13,15 L16,12 L21,17 M17,8 A1.5,1.5 0 1 1 14,8 A1.5,1.5 0 1 1 17,8"},
            {"Screen","M3,4 H21 V17 H3 Z M12,17 V21 M8,21 H16"},
            {"Share","M8,9 H4 V21 H20 V9 H16 M12,3 V15 M7,8 L12,3 L17,8"},
            {"History","M3,12 A9,9 0 1 1 6,19 M2,6 L3,12 L8,10 M12,7 V12 L16,14"},
            {"Stack","M3,4 H21 V10 H3 Z M3,14 H21 V20 H3 Z"},
            {"Keyboard","M2,5 H22 V19 H2 Z M6,9 H7 M11,9 H12 M16,9 H17 M6,12 H7 M11,12 H12 M16,12 H17 M8,15 H16"},
            {"Pin","M13.5,3.5 L20.5,10.5 M15,5 L11.5,8.5 Q9,8.5 7.5,10 L14,16.5 Q15.5,15 15.5,12.5 L19,9 M10.75,13.25 L4,20"},
            {"Power","M12,2 V11 M7,5 A9,9 0 1 0 17,5"}
        };
        public static FrameworkElement Symbol(string name,double size)
        {
            var shell=new Viewbox{Width=size,Height=size,Stretch=Stretch.Uniform,SnapsToDevicePixels=false};
            var area=new Canvas{Width=24,Height=24,UseLayoutRounding=false};
            var icon=new Path{Data=Geometry.Parse(shapes[name]),StrokeThickness=name=="More"?3.7:1.85,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
            icon.SetBinding(Shape.StrokeProperty,new Binding{Source=shell,Path=new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty)});
            area.Children.Add(icon);shell.Child=area;
            return shell;
        }
        public static StackPanel Caption(string icon,string label,double size)
        {
            var stack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            if(!String.IsNullOrEmpty(icon)) stack.Children.Add(Symbol(icon,size));
            if(!String.IsNullOrEmpty(label)) stack.Children.Add(new TextBlock{Text=label,Margin=new Thickness(icon==null?0:7,0,0,0),
                VerticalAlignment=VerticalAlignment.Center});
            return stack;
        }
        public static void SetIcon(Button button,string icon,string label,string hint,double size)
        {
            button.Content=Caption(icon,label,size);
            var name=String.IsNullOrEmpty(label)?hint:label;
            if(!String.IsNullOrEmpty(name)) AutomationProperties.SetName(button,name);
            if(!String.IsNullOrEmpty(hint)) button.ToolTip=hint;
        }
        public static Button ActionButton(string label,string icon,string style,Action clicked)
        {
            var b=new Button{Style=Style(style)};
            SetIcon(b,icon,label,null,17);b.Click+=delegate{clicked();};return b;
        }
        public static void Tint(FrameworkElement item,DependencyProperty property,string key){ item.SetResourceReference(property,key); }
        public static TextBlock Label(string text,double size,bool bold,string color)
        {
            var t=new TextBlock{Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
            t.SetResourceReference(TextBlock.ForegroundProperty,color);
            return t;
        }
        public static void Title(Window w,FrameworkElement buttons,double height)
        {
            w.Icon=Logo;
            WindowChrome.SetWindowChrome(w,new WindowChrome{CaptionHeight=height,ResizeBorderThickness=new Thickness(w.ResizeMode==ResizeMode.NoResize?0:5),
                GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
            WindowChrome.SetIsHitTestVisibleInChrome(buttons,true);
            w.SourceInitialized+=delegate{Round(w);};
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
        public static void Round(Window w)
        {
            int corner=2,dark=Night?1:0;
            var hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if(hwnd!=IntPtr.Zero)
            {
                DwmSetWindowAttribute(hwnd,33,ref corner,4);
                DwmSetWindowAttribute(hwnd,20,ref dark,4);
            }
        }
        public static void Error(Window owner,Exception ex)
        {
            var current=Application.Current;
            if(current==null || current.Dispatcher.HasShutdownStarted || current.Dispatcher.HasShutdownFinished)return;
            while(ex is System.Reflection.TargetInvocationException && ex.InnerException!=null) ex=ex.InnerException;
            string message=ex is OutOfMemoryException?"图片较大或格式不受支持，请尝试较小的图片。":ex.Message;
            if(owner!=null && owner.IsVisible) MessageBox.Show(owner,message,"拾屏",MessageBoxButton.OK,MessageBoxImage.Warning);
            else MessageBox.Show(message,"拾屏",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        public static bool Confirm(Window owner,string text)
        {
            return MessageBox.Show(owner,text,"拾屏",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        public static T Part<T>(FrameworkElement scope,string name) where T:class
        {
            T found=scope.FindName(name) as T;
            if(found==null) throw new InvalidOperationException("找不到界面控件 "+name);
            return found;
        }
    }
    internal sealed class Menu
    {
        readonly ContextMenu popup=new ContextMenu{MinWidth=166,Placement=PlacementMode.Bottom,VerticalOffset=4};
        internal ContextMenu Popup { get { return popup; } }
        public Menu Item(string name,string symbol,Action handler,bool enabled=true)
        {
            var item=new MenuItem{Header=name,IsEnabled=enabled};
            if(!String.IsNullOrEmpty(symbol)) item.Icon=UI.Symbol(symbol,16);
            item.Click+=delegate{handler();};
            popup.Items.Add(item);return this;
        }
        public Menu Line(){popup.Items.Add(new Separator());return this;}
        public void Show(FrameworkElement anchor)
        {
            popup.PlacementTarget=anchor;popup.IsOpen=true;
        }
    }
}
