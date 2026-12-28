using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using D=System.Drawing;

namespace ShiPing
{
    internal sealed partial class Shell
    {
        internal readonly CanvasView Pad=new CanvasView();
        ScrollViewer viewport;
        readonly Dictionary<Tool,Button> toolButtons=new Dictionary<Tool,Button>();
        readonly string[] palette={"#FF4259","#FF9928","#FFDF40","#35CD80","#208AFF","#A26AF6","#FFFFFF","#161F2E"};
        readonly string[] colorNames={"红色","橙色","黄色","绿色","蓝色","紫色","白色","黑色"};
        int inkIndex=0,markerIndex=2,weight=1;
        internal Shot Current{get;private set;}
        internal Scene State{get;private set;}
        internal D.Bitmap Output{get;private set;}
        D.Bitmap original;
        bool autoFit=true;
        double ratio=1;
        TextBox entry;
        TextBox imageName;
        bool updatingName;
        D.Point anchor;
        Canvas entryLayer;
        bool initialized;
        double Density{get{return VisualTreeHelper.GetDpi(Win).DpiScaleX;}}
        readonly Dictionary<Tool,int[]> sizes=new Dictionary<Tool,int[]>{
            {Tool.Pen,new[]{2,4,8}},{Tool.Highlighter,new[]{12,22,38}},
            {Tool.Erase,new[]{12,30,64}},{Tool.Pixelate,new[]{8,16,32}},
            {Tool.Text,new[]{18,28,44}},{Tool.Number,new[]{26,38,56}}
        };
        void SetupEditor()
        {
            imageName=Get<TextBox>("ShotName");
            Link("NameIcon","Pen",null,"重命名当前截图",FocusName);
            imageName.GotKeyboardFocus+=delegate{imageName.SelectAll();};
            imageName.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(!imageName.IsKeyboardFocusWithin){imageName.Focus();imageName.SelectAll();e.Handled=true;}
            };
            imageName.LostKeyboardFocus+=delegate{CommitName();};
            imageName.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key!=Key.Escape && e.Key!=Key.Return)return;
                e.Handled=true;
                if(e.Key==Key.Escape)ShowName();else if(!CommitName())return;
                Keyboard.ClearFocus();
            };
            viewport=Get<ScrollViewer>("Viewport");
            Get<Grid>("Surface").Children.Add(Pad);
            entryLayer=new Canvas{ClipToBounds=true};
            Get<Grid>("Surface").Children.Add(entryLayer);
            Pad.Finish=CommitGesture;
            // Only inspect the visible, rendered version including any redactions.
            Pad.FitText=stroke=>Output==null?stroke.Box:
                TextSwipe.OnPhoto(Output,Pad.Area,stroke,(float)Math.Min(2,1/ratio));
            Pad.TypeAt=StartTyping;
            Pad.Hint=Notify;
            Pad.Pan=(dx,dy)=>{
                viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset+dx);
                viewport.ScrollToVerticalOffset(viewport.VerticalOffset+dy);
            };
            Pad.ZoomByWheel=(delta,pt)=>Zoom(delta>0?1.2:1/1.2,pt);
            viewport.SizeChanged+=delegate{if(autoFit)FitToWindow();};
            Win.PreviewKeyDown+=EditorKeys;
            Win.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs e){
                if(entry!=null && !entry.IsMouseOver) EndTyping(true);
                if(imageName.IsKeyboardFocusWithin && !imageName.IsMouseOver){CommitName();Keyboard.ClearFocus();}
            };
            AddTool(Tool.Pan,"移动","拖动查看放大的图片，滚轮缩放");
            DivideTools();
            AddTool(Tool.Arrow,"箭头","拖动绘制箭头");
            AddTool(Tool.Pen,"画笔","自由绘制线条");
            AddTool(Tool.Highlighter,"荧光笔","透明高亮标记");
            AddTool(Tool.Box,"矩形","拖动画框，按住 Shift 画正方形");
            AddTool(Tool.Oval,"圆形","拖动绘制椭圆，按住 Shift 画正圆");
            AddTool(Tool.Text,"文字","在图上单击添加文字");
            AddTool(Tool.Number,"序号","单击添加连续编号");
            DivideTools();
            AddTool(Tool.Pixelate,"马赛克","框选打码。隐私信息建议使用遮盖");
            AddTool(Tool.Cover,"遮盖","用纯黑色块完全遮挡内容");
            AddTool(Tool.Erase,"橡皮擦","擦除标注，露出原图");
            AddTool(Tool.Crop,"裁剪","拖动框选，保留选区");
            DivideTools();
            AddTool(Tool.Ocr,"提取文字","横划单行或框选多行，离线识别并复制");
            Link("Undo","Undo",null,"撤销  Ctrl + Z",()=>MoveHistory(-1));
            Link("Redo","Redo",null,"重做  Ctrl + Y",()=>MoveHistory(1));
            Link("Reset","Reset",null,"恢复原图，可撤销",()=>CommitGesture(new Edit{Kind=Tool.Reset}));
            Link("ZoomOut","Minus",null,"缩小",()=>Zoom(1/1.25,null));
            Link("ZoomIn","Plus",null,"放大",()=>Zoom(1.25,null));
            Link("Fit","Fit",null,"适应窗口",FitToWindow);
            Button("Percent").Click+=delegate{if(Current!=null)Zoom(1/(ratio*Density),null);};
            Link("Delete","Trash",null,"删除当前截图  Delete",()=>{if(Current!=null)DeleteShots(new[]{Current});});
            Link("Save","Save","另存为","将当前效果保存为 PNG  Ctrl + S",SaveCurrent);
            Link("Copy","Copy","复制当前","复制当前图片  Ctrl + C",CopyCurrent);
            ChooseTool(Tool.Arrow);
            initialized=true;
        }
        void FocusName()
        {
            if(Current==null || Current.Broken)return;
            imageName.Focus();imageName.SelectAll();
        }
        void ShowName()
        {
            imageName.Text=Current==null?"":Current.FileLabel;
            imageName.CaretIndex=0;
            imageName.ToolTip=Current==null?"重命名截图":Current.Picture+"\n单击修改，回车保存，留空恢复自动命名";
        }
        internal bool CommitName()
        {
            if(updatingName || imageName==null || Current==null || State==null || Output==null || imageName.Text==Current.FileLabel)return true;
            updatingName=true;
            try
            {
                store.Rename(Current,State,imageName.Text,Output);ShowName();
                Get<TextBlock>("ImageSize").ToolTip=Current.Description+"   ·   已保存到本机";
                Notify("已保存为 "+Current.FileLabel+".png");return true;
            }
            catch(Exception ex){ShowName();Notify(ex.Message);return false;}
            finally{updatingName=false;}
        }
        void AddTool(Tool kind,string label,string hint)
        {
            var b=new Button{Width=kind==Tool.Ocr?80:56,Margin=new Thickness(1,1,1,1),Padding=new Thickness(1),ToolTip=hint};
            var content=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            content.Children.Add(UI.Symbol(kind.ToString(),21));
            content.Children.Add(new TextBlock{Text=label,FontSize=12,Margin=new Thickness(0,4,0,0),HorizontalAlignment=HorizontalAlignment.Center});
            b.Content=content;AutomationProperties.SetName(b,label);
            b.Click+=delegate{ChooseTool(kind);};
            Get<StackPanel>("Tools").Children.Add(b);toolButtons[kind]=b;
        }
        void DivideTools()
        {
            Get<StackPanel>("Tools").Children.Add(new Border{Style=UI.Style("RuleV"),Margin=new Thickness(5,0,5,0),Height=26});
        }
        internal void ChooseTool(Tool mode)
        {
            EndTyping(true);
            Pad.UpdateTool(mode);
            foreach(var entryPair in toolButtons)
            {
                bool active=mode==entryPair.Key;
                var b=entryPair.Value;
                if(active)b.SetResourceReference(Control.BackgroundProperty,"Pale");
                else b.Background=Brushes.Transparent;
                b.SetResourceReference(Control.ForegroundProperty,active || entryPair.Key==Tool.Ocr?"Green":"Ink");
                b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            }
            RefreshOptions();
            ShowEraserBase();
        }
        void ShowEraserBase()
        {
            Pad.Unmarked=null;
            if(Pad.Mode==Tool.Erase && original!=null && State!=null)
                using(var raw=Pixels.Crop(original,State.Visible)) Pad.Unmarked=Pixels.Source(raw);
        }
        void RefreshOptions()
        {
            var props=Get<StackPanel>("Props");props.Children.Clear();
            Tool mode=Pad.Mode;
            int index=mode==Tool.Highlighter?markerIndex:inkIndex;
            Pad.Ink=UI.ColorOf(palette[index]);
            int[] scale;
            if(!sizes.TryGetValue(mode,out scale)) scale=new[]{2,4,7};
            Pad.WidthPx=scale[weight];
            if(mode==Tool.Ocr || mode==Tool.Pan || mode==Tool.Crop || mode==Tool.Cover)
            {
                string help=mode==Tool.Ocr?"横划一行文字，或拖框选择多行":mode==Tool.Pan?"拖动画布平移，滚动鼠标滚轮缩放":
                    mode==Tool.Crop?"拖动框选要保留的部分，松开裁剪":"拖动框选，用纯黑色块遮挡敏感信息";
                var tip=UI.Label(help,13,false,"Quiet");
                tip.Margin=new Thickness(6,0,12,0);props.Children.Add(tip);
                if(mode==Tool.Ocr)
                {
                    var readAll=UI.ActionButton("识别整张","Ocr","Base",()=>{if(Output!=null)Ocr(new D.Rectangle(D.Point.Empty,Output.Size));});
                    readAll.SetResourceReference(Control.ForegroundProperty,"Green");readAll.SetResourceReference(Control.BackgroundProperty,"Pale");
                    props.Children.Add(readAll);
                }
                return;
            }
            if(mode!=Tool.Pixelate && mode!=Tool.Erase)
            {
                for(int i=0;i<palette.Length;i++)
                {
                    int n=i;
                    var b=new Button{Width=29,Height=30,Padding=new Thickness(0),ToolTip=colorNames[i]};
                    AutomationProperties.SetName(b,colorNames[i]);
                    var circle=new Ellipse{Width=16,Height=16,Fill=UI.Paint(palette[i]),
                        Stroke=UI.Paint("#505D7E89"),StrokeThickness=0.8};
                    var outer=new Border{Width=23,Height=23,CornerRadius=new CornerRadius(12),Child=circle,
                        BorderThickness=new Thickness(1.7),BorderBrush=Brushes.Transparent};
                    if(i==index) outer.SetResourceReference(Border.BorderBrushProperty,"Ink");
                    b.Content=outer;
                    b.Click+=delegate{
                        if(mode==Tool.Highlighter)markerIndex=n;else inkIndex=n;
                        RefreshOptions();
                    };
                    props.Children.Add(b);
                }
                props.Children.Add(new Border{Style=UI.Style("RuleV"),Height=17,Margin=new Thickness(11,0,9,0)});
            }
            else props.Children.Add(UI.Label(mode==Tool.Erase?"橡皮大小   ":"色块大小   ",12,false,"Quiet"));
            for(int i=0;i<3;i++)
            {
                int n=i;
                var b=new Button{Width=33,Height=30,Padding=new Thickness(0),Margin=new Thickness(1,0,1,0),ToolTip=scale[i]+" px"};
                if(weight==n) b.SetResourceReference(Control.BackgroundProperty,"Pale");
                string name=(new[]{"小","中","大"})[i];
                AutomationProperties.SetName(b,name);
                if(mode==Tool.Text || mode==Tool.Number || mode==Tool.Pixelate) b.Content=name;
                else
                {
                    var dot=new Ellipse{Width=5+3*i,Height=5+3*i};
                    dot.SetResourceReference(Shape.FillProperty,weight==n?"Green":"Quiet");b.Content=dot;
                }
                b.Click+=delegate{weight=n;RefreshOptions();};props.Children.Add(b);
            }
            string extra=mode==Tool.Text?"单击输入，回车确认":mode==Tool.Erase?"擦除标注，保留原图":
                mode==Tool.Pixelate?"敏感信息建议用「遮盖」":mode==Tool.Number?"下一个序号  "+(State==null?1:State.NextNumber()):"";
            if(extra.Length>0)
            {
                var t=UI.Label(extra,12,false,"Quiet");t.Margin=new Thickness(13,0,0,0);props.Children.Add(t);
            }
        }
        internal void OpenPhoto(Shot target)
        {
            if(target==Current && original!=null) return;
            EndTyping(true); ReleasePhoto();
            if(target==null || target.Broken){ShowWorkspace(false);return;}
            try
            {
                State=store.Load(target);
                original=Pixels.Load(target.Original);
                Output=Painter.Flatten(original,State);
                Current=target;
                  ShowName();
                ShowWorkspace(true);
                Present(true);
                if(Pad.Mode==Tool.Ocr || Pad.Mode==Tool.Crop || Pad.Mode==Tool.Erase || Pad.Mode==Tool.Cover)
                    ChooseTool(Tool.Arrow);
            }
            catch(Exception ex)
            {
                ReleasePhoto();target.Fail();ShowWorkspace(false);Notify("无法读取这条记录  "+ex.Message);
            }
        }
        void ShowWorkspace(bool active)
        {
            Get<Grid>("Empty").Visibility=active?Visibility.Collapsed:Visibility.Visible;
            Get<Grid>("Editor").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            UpdateStatus();
        }
        internal void ReleasePhoto()
        {
            EndTyping(false);Pad.Cancel();
            Pad.Image=null;Pad.Unmarked=null;Pad.Area=D.Rectangle.Empty;
            if(original!=null) original.Dispose();original=null;
            if(Output!=null)Output.Dispose();Output=null;
            State=null;Current=null;Pad.InvalidateVisual();
        }
        void Present(bool fit)
        {
            Pad.Area=State.Visible;
            Pad.Image=Pixels.UpdateView(Output,Pad.Image);
            Pad.InvalidateVisual();
            ShowEraserBase();
            Get<TextBlock>("ImageSize").Text=Output.Width+" × "+Output.Height;
            Get<TextBlock>("ImageSize").ToolTip=Current.Description+"   ·   已保存到本机";
            Button("Undo").IsEnabled=State.CanUndo;
            Button("Redo").IsEnabled=State.CanRedo;
            Button("Reset").IsEnabled=State.Modified;
            if(Pad.Mode==Tool.Number)RefreshOptions();
            if(fit)
            {
                FitToWindow();
                Win.Dispatcher.BeginInvoke(new Action(()=>{if(autoFit)FitToWindow();}),DispatcherPriority.Loaded);
            }
        }
        void FitToWindow()
        {
            if(Current==null || !initialized) return;
            autoFit=true;
            double w=Math.Max(1,viewport.ActualWidth-52),h=Math.Max(1,viewport.ActualHeight-48);
            if(w<4 || h<4) return;
            ratio=Math.Min(Math.Min(w/Output.Width,h/Output.Height),2.0/Density);
            ResizePhoto();
            viewport.ScrollToHome();
        }
        void ResizePhoto()
        {
            if(Output==null)return;
            Pad.Width=Math.Max(1,Math.Round(Output.Width*ratio*Density)/Density);
            Pad.Height=Math.Max(1,Math.Round(Output.Height*ratio*Density)/Density);
            entryLayer.Width=Pad.Width;entryLayer.Height=Pad.Height;
            Button("Percent").Content=Math.Max(1,Math.Round(ratio*100*Density))+"%";
            Button("ZoomOut").IsEnabled=ratio*Density>0.031;
            Button("ZoomIn").IsEnabled=ratio*Density<7.99;
            if(entry!=null) PositionEntry();
        }
        void Zoom(double factor,Point? at)
        {
            if(Current==null) return;
            EndTyping(true);
            autoFit=false;
            double cx=viewport.ViewportWidth/2, cy=viewport.ViewportHeight/2;
            Point p=at??viewport.TranslatePoint(new Point(cx,cy),Pad);
            Point aim=Pad.TranslatePoint(p,viewport);
            double x=p.X/Math.Max(1,Pad.Width), y=p.Y/Math.Max(1,Pad.Height);
            ratio=Math.Min(8/ Density,Math.Max(Math.Min(0.03/Density,ratio),ratio*factor));
            ResizePhoto();viewport.UpdateLayout();
            viewport.ScrollToHorizontalOffset(Math.Max(0,24+x*Pad.Width-aim.X));
            viewport.ScrollToVerticalOffset(Math.Max(0,22+y*Pad.Height-aim.Y));
        }
        void Apply(Scene next)
        {
            if(Current==null || next==null)return;
            bool refit=next.Visible!=State.Visible;
            var image=Painter.Flatten(original,next);
            try {store.Save(Current,next,image);}
            catch{image.Dispose();throw;}
            Output.Dispose();Output=image;State=next;
            Present(refit);UpdateStatus();
        }
        internal void CommitGesture(Edit op)
        {
            if(State==null)return;
            Safe(()=>{
                if(op.Kind==Tool.Ocr)
                {
                    var box=op.Box;box.Offset(-State.Visible.X,-State.Visible.Y);Ocr(box);return;
                }
                if(op.Kind==Tool.Number) op.Text=State.NextNumber().ToString();
                if(op.Kind==Tool.Erase && !State.Modified){Notify("橡皮擦只擦除标注。隐藏原图内容可用「遮盖」。");return;}
                Apply(State.Next(op));
                if(op.Kind==Tool.Crop){ChooseTool(Tool.Arrow);Notify("已裁剪，可撤销");}
                if(op.Kind==Tool.Reset) Notify("已恢复原图，可撤销");
            });
        }
        internal void MoveHistory(int step)
        {
            if(State==null || (step<0 && !State.CanUndo) || (step>0 && !State.CanRedo))return;
            Pad.Cancel();Safe(()=>Apply(State.Jump(step)));
        }
        internal void StartTyping(D.Point pixel)
        {
            EndTyping(true);
            anchor=pixel;
            var foreground=new SolidColorBrush(Pad.Ink);
            entry=new TextBox{FontWeight=FontWeights.Bold,FontSize=Math.Max(14,Math.Min(88,Pad.WidthPx*ratio)),
                Foreground=foreground,CaretBrush=foreground,
                Background=Pad.Ink.G>180?UI.Paint("#E5162131"):UI.Paint("#ECFFFFFF"),
                BorderBrush=UI.Brush("Green"),AcceptsReturn=true,Padding=new Thickness(3,1,3,1),
                MaxLength=4096,TextWrapping=TextWrapping.NoWrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,ToolTip="回车确认，Shift + 回车换行，Esc 取消"};
            entryLayer.Children.Add(entry);PositionEntry();
            entry.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape){e.Handled=true;EndTyping(false);}
                if(e.Key==Key.Return && (Keyboard.Modifiers&ModifierKeys.Shift)==0){e.Handled=true;EndTyping(true);}
            };
            entry.LostKeyboardFocus+=delegate(object sender,KeyboardFocusChangedEventArgs e){if(sender==entry)EndTyping(true);};
            entry.Focus();Keyboard.Focus(entry);
        }
        void PositionEntry()
        {
            double x=(anchor.X-Pad.Area.X)*ratio,y=(anchor.Y-Pad.Area.Y)*ratio;
            double w=Math.Max(1,Pad.Width),h=Math.Max(1,Pad.Height);
            x=Math.Max(0,Math.Min(w-95,x-4));y=Math.Max(0,Math.Min(h-entry.FontSize*1.7-10,y-3));
            Canvas.SetLeft(entry,x);Canvas.SetTop(entry,y);
            entry.MinWidth=Math.Min(100,w-x);entry.MaxWidth=w-x;entry.MaxHeight=h-y;
        }
        internal void EndTyping(bool save)
        {
            if(save)CommitName();
            if(entry==null) return;
            var box=entry;entry=null;entryLayer.Children.Remove(box);
            if(!save || State==null || String.IsNullOrWhiteSpace(box.Text))return;
            string text=box.Text.TrimEnd();
            var color=Pad.Ink;
            var area=State.Visible;
            var x=anchor.X;var y=anchor.Y;
            using(var font=new D.Font("Microsoft YaHei UI",Pad.WidthPx,D.FontStyle.Bold,D.GraphicsUnit.Pixel))
            using(var g=D.Graphics.FromImage(Output))
            {
                var size=g.MeasureString(text,font,new D.SizeF(1000000,1000000),D.StringFormat.GenericTypographic);
                x=Math.Max(area.Left,Math.Min(x,area.Right-(int)Math.Ceiling(size.Width)-1));
                y=Math.Max(area.Top,Math.Min(y,area.Bottom-(int)Math.Ceiling(size.Height)-1));
            }
            CommitGesture(new Edit{Kind=Tool.Text,X=x,Y=y,X2=x,Y2=y,Width=Pad.WidthPx,Text=text,
                Color=D.Color.FromArgb(255,color.R,color.G,color.B).ToArgb()});
        }
        void EditorKeys(object sender,KeyEventArgs e)
        {
            if(entry!=null || Busy || imageName.IsKeyboardFocusWithin || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
            if(e.Key==Key.Escape && Pad.Drawing){Pad.Cancel();e.Handled=true;return;}
            if(e.Key==Key.Delete && Keyboard.Modifiers==ModifierKeys.None && !Pad.Drawing)
            {
                var target=Current??(List.SelectedItem as Shot);
                if(target!=null){DeleteShots(new[]{target});e.Handled=true;return;}
            }
            if(Keyboard.Modifiers==ModifierKeys.Control)
            {
                switch(e.Key)
                {
                    case Key.Z: MoveHistory(-1);break;
                    case Key.Y: MoveHistory(1);break;
                    case Key.C: CopyCurrent();break;
                    case Key.S: SaveCurrent();break;
                    default: return;
                }
                e.Handled=true;
            }
        }
        void SaveCurrent()
        {
            if(Output==null)return;
            EndTyping(true);
            var dialog=new Microsoft.Win32.SaveFileDialog{Title="保存当前图片",Filter="PNG 图片|*.png",AddExtension=true,
                DefaultExt=".png",FileName=Current.FileLabel+".png",InitialDirectory=store.Pictures,OverwritePrompt=true};
            Modal(()=>{
                if(dialog.ShowDialog(Win)!=true)return;
                  if(String.Equals(System.IO.Path.GetFullPath(dialog.FileName),Current.Picture,StringComparison.OrdinalIgnoreCase))
                  {
                      store.OutputFiles.Flush();
                      if(PictureOutput.Owned(Current,Current.Picture)){Notify("当前 PNG 已自动保存");return;}
                      throw new IOException("同名文件已在外部更改。请修改截图名称或选用另一个文件名。");
                  }
                if(System.IO.Path.GetFullPath(dialog.FileName).StartsWith(store.Root+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请在历史记录目录之外另存图片。");
                Files.Png(dialog.FileName,Output);Notify("图片已另存");
            });
        }
        void CopyCurrent()
        {
            if(Output==null)return;
            EndTyping(true);
            Safe(()=>{Pasteboard.CopyImage(Output);Notify("已复制当前图片，可粘贴到聊天窗口");});
        }
        internal void ReadNewCapture()
        {
            if(Output==null || Busy || Quitting)return;
            Safe(()=>Ocr(new D.Rectangle(D.Point.Empty,Output.Size),true));
        }
        void Ocr(D.Rectangle box,bool fromCapture=false)
        {
            if(Output==null)return;
            using(var owned=Pixels.Crop(Output,box))
            {
                Modal(()=>{
                    var reader=new Recognition(Win,settings,owned,fromCapture);
                    reader.Open();
                    if(Quitting || Win.Dispatcher.HasShutdownStarted)return;
                    if(reader.Copied) Notify("文字已复制");
                    else if(fromCapture && reader.Retry)
                        Win.Dispatcher.BeginInvoke(new Action(()=>{if(!Quitting)Request(CaptureMode.Text);}));
                    else if(!fromCapture)ChooseTool(Tool.Ocr);
                });
            }
        }
    }
}
