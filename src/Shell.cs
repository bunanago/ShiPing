using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D=System.Drawing;

namespace ShiPing
{
    internal sealed partial class Shell
    {
        internal readonly Window Win;
        internal readonly ObservableCollection<Shot> Items=new ObservableCollection<Shot>();
        internal readonly List<Shot> Chosen=new List<Shot>();
        internal readonly PinManager Pins;
        const string PinButtonTooltip="置顶到桌面（也可直接拖出截图到桌面）";
        const double PinDragThreshold=8.0;
        enum PinDragOrigin { None, HistoryList, PinButton, EditorCanvas }
        PinDragGhost pinDragGhost;
        PinDragOrigin pinDragOrigin;
        bool pinDragPending;
        bool pinDragActive;
        bool suppressPinClick;
        Point pinDragStart;
        Shot pinDragLead;
        List<Shot> pinDragTargets;
        internal bool IsPinDragActive { get { return pinDragActive; } }
        internal string PinDragGhostBadge { get { return pinDragGhost==null?null:pinDragGhost.BadgeText; } }
        readonly HistoryStore store;
        readonly Outbox outbox;
        readonly Preferences settings;
        internal readonly ListBox List;
        readonly ICollectionView view;
        readonly DispatcherTimer fade;
        readonly Action<CaptureMode> capture;
        readonly Func<Shortcut,bool> setShortcut;
        readonly Func<Shortcut,bool> setRecord;
        readonly Action toggleRecord;
        bool recording;
        readonly Action exit;
        readonly string[] filterLabels={"历史记录","今天","已编辑","已勾选"};
        int filter;
        bool changing;
        sealed class DeleteBatch
        {
            public readonly List<string> Ids;
            public DeleteBatch(IEnumerable<string> ids){Ids=new List<string>(ids);}
        }
        readonly List<DeleteBatch> deletedStack=new List<DeleteBatch>();
        internal int UndoDepth {get{return deletedStack.Count;}}
        internal bool Busy {get;private set;}
        public bool Quitting;
        public bool Blocked {get{return Busy || !Win.IsEnabled;}}
        internal T Get<T>(string name) where T:class {return UI.Part<T>(Win,name);}
        internal Button Button(string name){return Get<Button>(name);}
        internal void Link(string name,string icon,string label,string tooltip,Action handler)
        {
            var b=Button(name);UI.SetIcon(b,icon,label,tooltip,18);b.Click+=delegate{Safe(handler);};
        }
        internal void Safe(Action handler){try{handler();}catch(Exception ex){UI.Error(Win,ex);}}
        internal void Modal(Action handler)
        {
            if(Busy)return;
            Busy=true;
            try{Safe(handler);}
            finally{Busy=false;}
        }
        public Shell(HistoryStore history,Outbox outgoing,Preferences prefs,Action<CaptureMode> take,
            Func<Shortcut,bool> changeHotkey,Action quit,Func<Shortcut,bool> changeRecord=null,Action toggle=null,PinManager pins=null)
        {
            settings=prefs;store=history;outbox=outgoing;capture=take;setShortcut=changeHotkey;exit=quit;
            setRecord=changeRecord??(k=>false);toggleRecord=toggle??(()=>{});
            Pins=pins??PinManager.Shared;
            Win=UI.Read<Window>("Shell.xaml");
            var work=SystemParameters.WorkArea;
            Win.MinWidth=Math.Min(Win.MinWidth,Math.Max(580,work.Width-10));
            Win.MinHeight=Math.Min(Win.MinHeight,Math.Max(410,work.Height-10));
            Win.Width=Math.Min(work.Width-16,settings.Width);
            Win.Height=Math.Min(work.Height-16,settings.Height);
            UI.Title(Win,Get<StackPanel>("TitleActions"),47);
            Get<Image>("Brand").Source=UI.Logo;
            Get<ContentControl>("Art").Content=UI.Read<Viewbox>("Aurora.xaml");
            Get<ContentControl>("HistoryGlyph").Content=UI.Symbol("History",34);
            List=Get<ListBox>("Shots");
            view=CollectionViewSource.GetDefaultView(Items);
            view.Filter=Match;
            List.ItemsSource=view;
            List.SelectionChanged+=delegate{if(!changing)OpenPhoto(List.SelectedItem as Shot);};
            List.PreviewMouseRightButtonUp+=ListMenu;
            List.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(ItemButtonClick));
            Get<CheckBox>("SelectAll").Click+=delegate{
                bool value=Get<CheckBox>("SelectAll").IsChecked==true;
                SelectVisible(value);
            };
            fade=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(2.7)};
            fade.Tick+=delegate{fade.Stop();Get<Border>("Notice").Visibility=Visibility.Collapsed;};
            Link("Shortcut","Capture",null,"修改截图快捷键",()=>Modal(()=>{
                new KeyRecorder(Win,settings.CaptureKey,setShortcut).Open();
                UpdateShortcut();
            }));
            Link("MovieKey","Video",null,"修改录屏快捷键",()=>Modal(()=>{
                new KeyRecorder(Win,settings.RecordKey,setRecord,true).Open();UpdateShortcut();
            }));
            Link("Record","Record","开始录屏","录制当前屏幕",()=>{EndTyping(true);Pad.Cancel();toggleRecord();});
            Link("Movies","Folder",null,"打开录屏文件夹",()=>{store.Ensure();Sheet.OpenPath(store.Movies);});
            Link("Theme","Sun",null,null,SwitchTheme);
            Link("Settings","Settings",null,"设置",OpenSettings);
            Link("Minimize","Min",null,"最小化",()=>Win.WindowState=WindowState.Minimized);
            Link("Maximize","Max",null,"最大化",()=>Win.WindowState=Win.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
            Link("Hide","Close",null,"隐藏到系统托盘",HideToTray);
            Link("Snap","Capture","开始截图","拖动框选，横划一行文字可直接提取",()=>Request(CaptureMode.Region));
            Link("SnapOptions","Down",null,"更多截图方式",CaptureMenu);
            Get<ContentControl>("TrashHistoryIcon").Content=UI.Symbol("TrashHistory",18);
            Button("TrashHistory").Click+=delegate{Safe(OpenTrash);};
            var undoBtn=Button("UndoDelete");
            var undoCaption=UI.Caption("Undo","撤回",13);
            ((TextBlock)undoCaption.Children[1]).Margin=new Thickness(4,0,0,0);
            undoBtn.Content=undoCaption;
            AutomationProperties.SetName(undoBtn,"撤回");
            undoBtn.ToolTip="撤回上一次删除";
            undoBtn.Click+=delegate{Safe(UndoLastDelete);};
            var dismissBtn=Button("DismissUndoDelete");
            UI.SetIcon(dismissBtn,"Close",null,"隐藏撤回提示",12);
            dismissBtn.Click+=delegate{Safe(DismissUndo);};
            Link("Filter","Filter",null,"筛选历史截图",FilterMenu);
            Link("Manage","More",null,"管理截图",ManageMenu);
            Link("Send","Send","发送所选","查看顺序和版本后，再选择发送方式",ShowReview);
            Link("Import","Folder","打开图片","从本机导入一张或多张图片",Import);
            Link("Start","Capture","开始截图",null,()=>Request(CaptureMode.Region));
            Button("AllAgain").Click+=delegate{Filter(0);};
            Button("DeletePicked").Click+=delegate{Safe(()=>DeleteShots(Chosen.ToList()));};
            Button("Uncheck").Click+=delegate{ClearChosen();};
            Win.StateChanged+=delegate{
                bool max=Win.WindowState==WindowState.Maximized;
                Get<Border>("Frame").Margin=max?new Thickness(SystemParameters.WindowResizeBorderThickness.Left+4):new Thickness(0);
                UI.SetIcon(Button("Maximize"),max?"Restore":"Max",null,max?"还原窗口":"最大化",17);
            };
            Win.Closing+=delegate(object sender,CancelEventArgs e){
                if(!Quitting){e.Cancel=true;HideToTray();}
            };
            Win.SizeChanged+=delegate{Adapt();};
            Win.DpiChanged+=delegate{Win.Dispatcher.BeginInvoke(new Action(()=>{Adapt();if(autoFit) FitToWindow();}));};
            Win.AllowDrop=true;
            Win.PreviewDragOver+=delegate(object sender,DragEventArgs e){
                e.Effects=!Busy && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
            };
            Win.Drop+=delegate(object sender,DragEventArgs e){
                if(Busy || !e.Data.GetDataPresent(DataFormats.FileDrop))return;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files!=null) Safe(()=>AddFiles(files));
            };
            SetupEditor();
            SetupPinning();
            UpdateThemeIcon();UpdateShortcut();Adapt();
            LoadList();
        }
        void SetupPinning()
        {
            var pinBtn=Button("Pin");
            UI.SetIcon(pinBtn,"Pin","置顶",PinButtonTooltip,16);
            pinBtn.Click+=delegate{
                if(suppressPinClick){suppressPinClick=false;return;}
                Safe(()=>PinCurrent(null));
            };
            pinBtn.PreviewMouseLeftButtonDown+=PinButtonPreviewMouseDown;
            List.PreviewMouseLeftButtonDown+=ListPreviewMouseDown;
            Pad.PreviewMouseLeftButtonDown+=CanvasPreviewMouseDown;
            Win.PreviewMouseMove+=WindowPreviewMouseMove;
            Win.PreviewMouseLeftButtonUp+=WindowPreviewMouseUp;
            Win.PreviewMouseRightButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(pinDragActive){CancelPinDrag();e.Handled=true;}
            };
            Win.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape && pinDragActive){CancelPinDrag();e.Handled=true;}
            };
            Win.LostMouseCapture+=delegate(object sender,MouseEventArgs e){
                if(pinDragActive && ReferenceEquals(e.OriginalSource,Win)) CancelPinDrag();
            };
            Win.Closed+=delegate{
                CancelPinDrag();
                Pins.Changed-=PinsChanged;
            };
            Pins.Changed+=PinsChanged;
            UpdatePinButtonState();
        }
        void PinsChanged(object sender,EventArgs e)
        {
            if(Quitting || Win.Dispatcher.HasShutdownStarted)return;
            UpdatePinButtonState();
        }
        void UpdatePinButtonState()
        {
            if(!initialized)return;
            var pin=Button("Pin");
            int n=Pins.Count;
            pin.ToolTip=n>0?PinButtonTooltip+"（当前 "+n+" 个置顶窗口）":PinButtonTooltip;
        }
        static DependencyObject ParentOf(DependencyObject node)
        {
            if(node==null)return null;
            if(node is Visual || node is System.Windows.Media.Media3D.Visual3D)
            {
                var parent=VisualTreeHelper.GetParent(node);
                if(parent!=null)return parent;
            }
            return LogicalTreeHelper.GetParent(node);
        }
        static bool IsExcludedDragSource(DependencyObject origin,DependencyObject stopAt)
        {
            for(var cur=origin;cur!=null && cur!=stopAt;cur=ParentOf(cur))
            {
                if(cur is CheckBox || cur is ButtonBase || cur is ScrollBar || cur is Thumb) return true;
            }
            return false;
        }
        void ListPreviewMouseDown(object sender,MouseButtonEventArgs e)
        {
            if(Busy || e.ClickCount>1)return;
            var origin=e.OriginalSource as DependencyObject;
            var container=origin==null?null:ItemsControl.ContainerFromElement(List,origin) as ListBoxItem;
            if(container==null || IsExcludedDragSource(origin,container))return;
            var item=container.DataContext as Shot;
            if(item==null || item.Broken)return;
            BeginHistoryCardPress(item,e.GetPosition(Win));
        }
        void PinButtonPreviewMouseDown(object sender,MouseButtonEventArgs e)
        {
            if(Busy || Current==null || Current.Broken || e.ClickCount>1)return;
            suppressPinClick=false;
            BeginPinButtonPress(e.GetPosition(Win));
        }
        void CanvasPreviewMouseDown(object sender,MouseButtonEventArgs e)
        {
            if(Busy || Pad.Mode!=Tool.Pan || Current==null || Current.Broken || Output==null || e.ClickCount>1)return;
            BeginCanvasPanPress(e.GetPosition(Win));
        }
        void WindowPreviewMouseMove(object sender,MouseEventArgs e)
        {
            if(!pinDragPending && !pinDragActive)return;
            if(e.LeftButton!=MouseButtonState.Pressed){CancelPinDrag();return;}
            if(UpdatePinDrag(e.GetPosition(Win),PinManager.CursorPositionDip(),null))
                e.Handled=true;
        }
        void WindowPreviewMouseUp(object sender,MouseButtonEventArgs e)
        {
            if(!pinDragPending && !pinDragActive)return;
            bool wasActive=pinDragActive;
            Safe(()=>CompletePinDrag(PinManager.CursorPositionDip(),null));
            if(wasActive) e.Handled=true;
        }
        internal void BeginHistoryCardPress(Shot item,Point startInWin)
        {
            CancelPinDrag();
            if(Busy || item==null || item.Broken)return;
            var targets=new List<Shot>();
            if(item.Chosen && Chosen.Count>=2)
            {
                foreach(var s in Chosen)
                    if(s!=null && !s.Broken && !targets.Contains(s)) targets.Add(s);
            }
            if(targets.Count==0) targets.Add(item);
            pinDragOrigin=PinDragOrigin.HistoryList;
            pinDragPending=true;
            pinDragStart=startInWin;
            pinDragLead=item;
            pinDragTargets=targets;
        }
        internal void BeginPinButtonPress(Point startInWin)
        {
            CancelPinDrag();
            if(Busy || Current==null || Current.Broken)return;
            pinDragOrigin=PinDragOrigin.PinButton;
            pinDragPending=true;
            pinDragStart=startInWin;
            pinDragLead=Current;
            pinDragTargets=new List<Shot>{Current};
        }
        internal void BeginCanvasPanPress(Point startInWin)
        {
            CancelPinDrag();
            if(Busy || Pad.Mode!=Tool.Pan || Current==null || Current.Broken || Output==null)return;
            pinDragOrigin=PinDragOrigin.EditorCanvas;
            pinDragPending=true;
            pinDragStart=startInWin;
            pinDragLead=Current;
            pinDragTargets=new List<Shot>{Current};
        }
        internal bool UpdatePinDrag(Point posInWin,Point screenDip,bool? outsideOverride=null)
        {
            if(!pinDragPending && !pinDragActive)return false;
            bool outside=outsideOverride.HasValue?outsideOverride.Value:PinManager.IsPointOutsideWindow(Win,screenDip);
            if(!pinDragActive)
            {
                if(pinDragOrigin==PinDragOrigin.EditorCanvas)
                {
                    if(Pad.Mode!=Tool.Pan || Current==null || Current.Broken || Output==null)
                    {
                        CancelPinDrag();
                        return false;
                    }
                    if(!outside)return false;
                    StartActivePinDrag(screenDip,true);
                    Pad.Cancel();
                    return true;
                }
                double dx=posInWin.X-pinDragStart.X,dy=posInWin.Y-pinDragStart.Y;
                if((dx*dx+dy*dy)<PinDragThreshold*PinDragThreshold)return false;
                if(pinDragOrigin==PinDragOrigin.PinButton) suppressPinClick=true;
                StartActivePinDrag(screenDip,outside);
                return true;
            }
            if(pinDragGhost!=null) pinDragGhost.UpdatePosition(screenDip,outside);
            return true;
        }
        void StartActivePinDrag(Point screenDip,bool outside)
        {
            if(pinDragTargets==null || pinDragTargets.Count==0)
            {
                CancelPinDrag();
                return;
            }
            pinDragPending=false;
            pinDragActive=true;
            if(Win.IsVisible && Mouse.LeftButton==MouseButtonState.Pressed && Mouse.Captured!=Win)
                Win.CaptureMouse();
            var thumb=ResolveDragPreview(pinDragLead);
            if(pinDragGhost==null) pinDragGhost=new PinDragGhost();
            pinDragGhost.Begin(thumb,pinDragTargets.Count,screenDip,outside);
        }
        BitmapSource ResolveDragPreview(Shot lead)
        {
            if(lead==null)return null;
            if(lead==Current && entry!=null) EndTyping(true);
            if(lead==Current && Output!=null) return Pixels.Source(Output);
            if(lead.Thumb!=null) return lead.Thumb;
            return RenderPinnedBitmap(lead);
        }
        internal IList<PinWindow> CompletePinDrag(Point screenDip,bool? outsideOverride=null)
        {
            var created=new List<PinWindow>();
            if(!pinDragPending && !pinDragActive)return created;
            bool wasActive=pinDragActive;
            var targets=pinDragTargets;
            CancelPinDrag();
            if(!wasActive || targets==null || targets.Count==0)return created;
            bool outside=outsideOverride.HasValue?outsideOverride.Value:PinManager.IsPointOutsideWindow(Win,screenDip);
            if(!outside)return created;
            var pinned=PinShots(targets,screenDip);
            if(pinned!=null) created.AddRange(pinned);
            return created;
        }
        internal void CancelPinDrag()
        {
            pinDragPending=false;
            pinDragActive=false;
            suppressPinClick=false;
            pinDragOrigin=PinDragOrigin.None;
            pinDragLead=null;
            pinDragTargets=null;
            if(pinDragGhost!=null && pinDragGhost.IsActive) pinDragGhost.End();
            if(Win.IsMouseCaptured) Win.ReleaseMouseCapture();
        }
        internal BitmapSource RenderPinnedBitmap(Shot shot)
        {
            if(shot==null || shot.Broken)return null;
            if(shot==Current && Output!=null)
            {
                EndTyping(true);
                return Output==null?null:Pixels.Source(Output);
            }
            using(var rendered=store.Render(shot,false))
                return Pixels.Source(rendered);
        }
        internal IList<PinWindow> PinShots(IList<Shot> targets,Point? screenCenterDip=null)
        {
            var created=new List<PinWindow>();
            if(targets==null || targets.Count==0)return created;
            var list=targets.Where(s=>s!=null && !s.Broken).Distinct().ToList();
            if(list.Count==0)return created;
            EndTyping(true);
            var requests=new List<PinRequest>();
            int failed=0;
            foreach(var shot in list)
            {
                try
                {
                    var bmp=RenderPinnedBitmap(shot);
                    if(bmp!=null) requests.Add(new PinRequest(bmp,shot.FileLabel,shot.Id));
                    else failed++;
                }
                catch(Exception){failed++;}
            }
            if(requests.Count==1)
            {
                var single=requests[0];
                var pinned=Pins.Pin(single.Image,single.Title,single.ShotId,screenCenterDip);
                if(pinned!=null) created.Add(pinned);
            }
            else if(requests.Count>1)
            {
                var batch=Pins.PinBatch(requests,screenCenterDip);
                if(batch!=null) created.AddRange(batch);
            }
            if(created.Count>0)
            {
                if(failed>0) Notify("已置顶 "+created.Count+" 张，"+failed+" 张未能读取");
                else Notify(created.Count==1?"已置顶到桌面，可自由拖动和缩放":"已置顶 "+created.Count+" 张图片到桌面");
            }
            else if(failed>0)
            {
                Notify("未能置顶图片，请确认记录完整");
            }
            return created;
        }
        internal PinWindow PinCurrent(Point? screenCenterDip=null)
        {
            if(Current==null || Current.Broken)return null;
            var list=PinShots(new[]{Current},screenCenterDip);
            return list.Count>0?list[0]:null;
        }
        internal void CloseAllPins()
        {
            int count=Pins.Count;
            if(count==0)return;
            Pins.CloseAll();
            Notify("已关闭 "+count+" 个置顶窗口");
        }
        void Adapt()
        {
            AdaptTo(Win.ActualWidth>1?Win.ActualWidth:Win.Width);
        }
        internal void AdaptTo(double w)
        {
            double side=w<810?214:w<1000?242:260;
            Get<ColumnDefinition>("SideColumn").Width=new GridLength(side);
            bool narrowSide=w<810;
            var deletePicked=Button("DeletePicked");
            var delCaption=UI.Caption("Trash",narrowSide?"删除":"删除所选",13);
            ((TextBlock)delCaption.Children[1]).Margin=new Thickness(3,0,0,0);
            deletePicked.Content=delCaption;
            deletePicked.Padding=narrowSide?new Thickness(5,0,6,0):(w<1000?new Thickness(6,0,7,0):new Thickness(7,0,8,0));
            deletePicked.Margin=narrowSide?new Thickness(4,0,2,0):(w<1000?new Thickness(6,0,3,0):new Thickness(8,0,4,0));
            double buttonWidth=Math.Max(30,Math.Min(56,Math.Floor((w-side-78)/13)-2));
            foreach(var pair in toolButtons)
            {
                bool ocr=pair.Key==Tool.Ocr;
                pair.Value.Width=buttonWidth+(ocr?24:0);
                ((StackPanel)pair.Value.Content).Children[1].Visibility=w<815?Visibility.Collapsed:Visibility.Visible;
            }
            Get<TextBlock>("ImageSize").Visibility=Get<Border>("SizeRule").Visibility=w<1010?Visibility.Collapsed:Visibility.Visible;
            Get<TextBlock>("Suffix").Visibility=w<775?Visibility.Collapsed:Visibility.Visible;
            Button("ZoomOut").Visibility=Button("ZoomIn").Visibility=w<760?Visibility.Collapsed:Visibility.Visible;
            Button("Fit").Visibility=w<700?Visibility.Collapsed:Visibility.Visible;
            Button("NameIcon").Visibility=w<665?Visibility.Collapsed:Visibility.Visible;
            Button("NameIcon").Width=w<1120?32:81;
            UI.SetIcon(Button("NameIcon"),"Pen",w<1120?null:"重命名","重命名当前截图，清空可恢复自动命名",16);
            Button("MovieKey").Visibility=w<755?Visibility.Collapsed:Visibility.Visible;
            Button("Shortcut").Visibility=w<655?Visibility.Collapsed:Visibility.Visible;
            var pin=Button("Pin");
            if(w<810)
            {
                pin.Width=43;
                pin.Padding=new Thickness(2,7,2,7);
                UI.SetIcon(pin,"Pin",null,PinButtonTooltip,17);
                AutomationProperties.SetName(pin,"置顶");
            }
            else
            {
                pin.Width=w<943?72:78;
                pin.Padding=new Thickness(w<943?8:10,7,w<943?8:10,7);
                UI.SetIcon(pin,"Pin","置顶",PinButtonTooltip,16);
            }
            UpdatePinButtonState();
            var copy=Button("Copy");
            if(w<943)
            {
                copy.Padding=new Thickness(12,7,12,7);
                UI.SetIcon(copy,"Copy","复制","复制当前图片  Ctrl + C",17);
            }
            else
            {
                copy.Padding=new Thickness(16,7,16,7);
                UI.SetIcon(copy,"Copy","复制当前","复制当前图片  Ctrl + C",17);
            }
            Button("Save").Width=w<943?43:91;
            if(w<943)
            {
                Get<TextBlock>("HistoryCount").Visibility=w<810?Visibility.Collapsed:Visibility.Visible;
                UI.SetIcon(Button("Save"),"Save",null,"另存为",17);
            }
            else
            {
                Get<TextBlock>("HistoryCount").Visibility=Visibility.Visible;
                UI.SetIcon(Button("Save"),"Save","另存为","将当前效果保存为 PNG  Ctrl + S",17);
            }
        }
        public void UpdateShortcut()
        {
            string name=settings.KeyConflict?"快捷键已占用":settings.CaptureKey.Text;
            UI.SetIcon(Button("Shortcut"),"Capture",name,"修改截图快捷键",17);
            Button("Shortcut").SetResourceReference(Control.ForegroundProperty,settings.KeyConflict?"DangerInk":"Quiet");
            Button("Start").ToolTip=name;
            Button("Snap").ToolTip=name;
            string video=settings.MovieConflict?"快捷键已占用":settings.RecordKey.Text;
            UI.SetIcon(Button("MovieKey"),"Video",video,"修改录屏快捷键",17);
            Button("MovieKey").SetResourceReference(Control.ForegroundProperty,settings.MovieConflict?"DangerInk":"Quiet");
            SetRecording(recording,false);
        }
        public void SetRecording(bool running,bool finishing)
        {
            recording=running;
            var b=Button("Record");
            b.IsEnabled=!finishing;Button("MovieKey").IsEnabled=!running;
            string note=running?"停止并保存 MP4":("录制当前屏幕 · "+settings.FrameRate+" 帧 · "+(settings.RecordSound?"包含系统声音":"不录声音"));
            if(!settings.MovieConflict && settings.RecordKey.Key!=0)note+="    "+settings.RecordKey.Text;
            UI.SetIcon(b,running?"Stop":"Record",finishing?"正在保存…":running?"停止录屏":"开始录屏",note,17);
            b.SetResourceReference(Control.ForegroundProperty,running?"DangerInk":"Ink");
            ((StackPanel)b.Content).Children[0].SetValue(System.Windows.Documents.TextElement.ForegroundProperty,UI.Brush("DangerInk"));
        }
        void UpdateThemeIcon()
        {
            UI.SetIcon(Button("Theme"),settings.Night?"Sun":"Moon",null,settings.Night?"切换到浅色":"切换到深色",18);
        }
        internal void SwitchTheme()
        {
            settings.Night=!settings.Night;UI.ChangeTheme(settings.Night);
            UI.Round(Win);UpdateThemeIcon();RefreshOptions();Pins.ApplyTheme();
            ClipBatch.Shared.ApplyTheme();InlineEditorWindow.ApplyThemeAll();settings.Save();
        }
        internal void Settings(){OpenSettings();}
        void OpenSettings()
        {
            EndTyping(true);
            Modal(()=>{
                var previous=store.Home;
                var panel=new SettingsPanel(Win,settings,outbox,store,setShortcut,setRecord,recording);
                panel.Open();
                if(Quitting || !Win.IsLoaded || Win.Dispatcher.HasShutdownStarted)return;
                if(!String.Equals(previous,store.Home,StringComparison.OrdinalIgnoreCase))ReloadLocation();
                UpdateShortcut();UpdateThemeIcon();
                if(panel.ExitRequested)Win.Dispatcher.BeginInvoke(exit);
            });
        }
        internal void ReloadLocation()
        {
            ReleasePhoto();
            Get<Border>("SavedMovie").Visibility=Visibility.Collapsed;
            changing=true;
            try
            {
                foreach(var row in Items)row.PropertyChanged-=ShotChanged;
                Items.Clear();Chosen.Clear();deletedStack.Clear();filter=0;view.Refresh();
            }
            finally{changing=false;}
            LoadList();
            Notify("保存位置已更新  "+store.Home);
        }
        public void Notify(string message)
        {
            Get<TextBlock>("NoticeText").Text=message;
            Get<Border>("Notice").Visibility=Visibility.Visible;fade.Stop();fade.Start();
        }
        public void Show()
        {
            if(!Win.IsVisible) Win.Show();
            if(Win.WindowState==WindowState.Minimized)Win.WindowState=WindowState.Normal;
            if(List.SelectedItem is Shot && Current!=List.SelectedItem)OpenPhoto((Shot)List.SelectedItem);
            if(!Win.Activate() && Win.IsVisible){Win.Topmost=true;Win.Topmost=false;Win.Activate();}
            Win.Focus();
            if(!Pins.HiddenForCapture && !Pins.TopmostPaused) Pins.RestoreTopmostAll();
        }
        public void SaveWindow()
        {
            if(Win.WindowState==WindowState.Normal && Win.ActualWidth>10 && Win.ActualHeight>10)
            {
                settings.Width=Win.ActualWidth;settings.Height=Win.ActualHeight;
                settings.Save();
            }
        }
        public void HideToTray()
        {
            if(Busy)return;
            CancelPinDrag();
            EndTyping(true);Safe(SaveWindow);Win.Hide();ReleasePhoto();
        }
        void Request(CaptureMode mode)
        {
            if(Busy)return;
            EndTyping(true);Pad.Cancel();capture(mode);
        }
        void CaptureMenu()
        {
            new Menu().Item("区域截图","Capture",()=>Request(CaptureMode.Region))
                .Item("划词截图","Ocr",()=>Request(CaptureMode.Text))
                .Item("全屏截图","Screen",()=>Request(CaptureMode.Screen))
                .Item("3 秒后框选","Clock",()=>Request(CaptureMode.Delayed))
                .Item("截上次区域","Reset",()=>Request(CaptureMode.Last),!DesktopCapture.LastArea.IsEmpty)
                .Line().Item("打开图片…","Folder",Import).Show(Button("SnapOptions"));
        }
        void FilterMenu()
        {
            var menu=new Menu();
            for(int i=0;i<filterLabels.Length;i++)
            {
                int key=i;menu.Item(i==0?"全部截图":filterLabels[key],i==filter?"Check":null,()=>Filter(key));
            }
            menu.Show(Button("Filter"));
        }
        internal Menu BuildManageMenu()
        {
            int trashed=SafeTrashCount();
            string trashLabel=trashed>0?"历史删除 ("+trashed+")":"历史删除";
            var menu=new Menu().Item("打开图片…","Folder",Import)
                .Item("勾选今天的截图","Clock",()=>AddToday(),Items.Count!=0);
            if(Chosen.Count>0)
                menu.Item("置顶所选 ("+Chosen.Count+")","Pin",()=>Safe(()=>PinShots(Chosen.ToList())));
            if(Pins.Count>0)
                menu.Item("关闭所有置顶 ("+Pins.Count+")","Close",CloseAllPins);
            return menu.Item(trashLabel,"TrashHistory",OpenTrash)
                .Item("管理存储","Settings",OpenSettings)
                .Line().Item("删除已勾选的截图","Trash",()=>DeleteShots(Chosen.ToList()),Chosen.Count>0);
        }
        void ManageMenu()
        {
            BuildManageMenu().Show(Button("Manage"));
        }
        internal Menu BuildListMenu(Shot item)
        {
            var menu=new Menu().Item("置顶到桌面","Pin",()=>Safe(()=>PinShots(new[]{item})),!item.Broken);
            if(item.Chosen && Chosen.Count>=2)
                menu.Item("置顶所选 ("+Chosen.Count+")","Pin",()=>Safe(()=>PinShots(Chosen.ToList())));
            return menu.Line()
                .Item(item.Chosen?"取消勾选":"加入发送列表","Check",()=>item.Chosen=!item.Chosen,!item.Broken)
                .Item("重命名","Pen",FocusName,!item.Broken)
                .Item("复制当前图片","Copy",CopyCurrent,!item.Broken)
                .Item("提取文字","Ocr",()=>ChooseTool(Tool.Ocr),!item.Broken)
                .Item("另存为…","Save",SaveCurrent,!item.Broken)
                .Line().Item("删除","Trash",()=>DeleteShots(new[]{item}));
        }
        void ListMenu(object sender,MouseButtonEventArgs e)
        {
            var origin=e.OriginalSource as DependencyObject;
            var container=origin==null?null:ItemsControl.ContainerFromElement(List,origin) as ListBoxItem;
            if(container==null)return;
            var item=container.DataContext as Shot;
            if(item==null)return;
            e.Handled=true;
            List.SelectedItem=item;
            BuildListMenu(item).Show(container);
        }
        void Import()
        {
            var dialog=new Microsoft.Win32.OpenFileDialog{Title="打开图片",Multiselect=true,CheckFileExists=true,
                Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"};
            Modal(()=>{if(dialog.ShowDialog(Win)==true)AddFiles(dialog.FileNames);});
        }
        void AddFiles(string[] files)
        {
            var created=new List<Shot>();
            int failed=0;
            EndTyping(true);
            foreach(string file in files)
            {
                if(!File.Exists(file) || !new[]{".png",".jpg",".jpeg",".bmp",".gif",".tif",".tiff"}.Contains(Path.GetExtension(file).ToLowerInvariant()))
                {failed++;continue;}
                try{ using(var bmp=Pixels.Load(file))created.Add(store.Create(bmp)); }
                catch(Exception){failed++;}
            }
            if(created.Count!=0)Insert(created);
            Notify(failed>0?"已导入 "+created.Count+" 张，"+failed+" 个文件未能读取":"已导入 "+created.Count+" 张图片");
        }
        void LoadList()
        {
            changing=true;
            try
            {
                foreach(var row in store.Entries()){row.PropertyChanged+=ShotChanged;Items.Add(row);}
            }
            catch(Exception ex){Notify("未能加载历史，请检查保存位置。"+ex.Message);}
            finally{changing=false;}
            FocusFirst();UpdateStatus();
        }
        internal void AddCaptured(Shot item)
        {
            Insert(new List<Shot>{item});
        }
        internal void SyncCapturedSilent(IList<Shot> entries)
        {
            if(entries==null || entries.Count==0)return;
            bool wasVisible=Win.IsVisible;
            var previous=List.SelectedItem as Shot;
            if(!wasVisible && Current!=null) ReleasePhoto();
            changing=true;
            try
            {
                foreach(var row in entries)
                {
                    if(row==null)continue;
                    if(Items.Any(x=>String.Equals(x.Id,row.Id,StringComparison.OrdinalIgnoreCase)))continue;
                    row.PropertyChanged+=ShotChanged;
                    Items.Insert(0,row);
                }
                view.Refresh();
                if(wasVisible && previous!=null && List.Items.Contains(previous))
                    List.SelectedItem=previous;
                else if(List.Items.Count>0)
                    List.SelectedIndex=0;
            }
            finally{changing=false;}
            if(wasVisible && Current==null && List.SelectedItem is Shot)
                OpenPhoto((Shot)List.SelectedItem);
            UpdateStatus();
        }
        internal void SyncEditedSilent(Shot edited)
        {
            if(edited==null)return;
            var existing=Items.FirstOrDefault(x=>String.Equals(x.Id,edited.Id,StringComparison.OrdinalIgnoreCase));
            if(existing==null)
            {
                SyncCapturedSilent(new[]{edited});
                return;
            }
            view.Refresh();
            if(Win.IsVisible && Current==existing)
            {
                ReleasePhoto();
                OpenPhoto(existing);
            }
            UpdateStatus();
        }
        internal bool OpenOcrFromCapture(D.Bitmap image)
        {
            if(image==null || Busy || Quitting)return false;
            bool retry=false;
            Modal(()=>{
                var reader=new Recognition(Win,settings,image,true);
                reader.Open();
                if(Quitting || Win.Dispatcher.HasShutdownStarted)return;
                if(reader.Copied) Notify("文字已复制");
                else if(reader.Retry) retry=true;
            });
            return retry;
        }
        void Insert(IList<Shot> entries)
        {
            EndTyping(true);
            changing=true;
            try
            {
                if(filter!=0){filter=0;view.Refresh();}
                foreach(var row in entries){row.PropertyChanged+=ShotChanged;Items.Insert(0,row);}
            }
            finally{changing=false;}
            ChooseTool(Tool.Arrow);FocusFirst();UpdateStatus();
        }
        void FocusFirst()
        {
            List.SelectedIndex=List.Items.Count==0?-1:0;
            var item=List.SelectedItem as Shot;
            OpenPhoto(item);
            if(item!=null)List.ScrollIntoView(item);
        }
        void ShotChanged(object sender,PropertyChangedEventArgs e)
        {
            if(e.PropertyName!="Chosen")return;
            var item=(Shot)sender;
            if(item.Chosen){if(!Chosen.Contains(item))Chosen.Add(item);}
            else Chosen.Remove(item);
            if(changing)return;
            if(filter==3) RefreshFilter();
            UpdateStatus();
        }
        void RefreshFilter()
        {
            var previous=List.SelectedItem as Shot;
            changing=true;
            try { view.Refresh(); }
            finally { changing=false; }
            if(previous!=null && List.Items.Contains(previous)){List.SelectedItem=previous;OpenPhoto(previous);}
            else FocusFirst();
        }
        internal void Filter(int value)
        {
            filter=value;
            RefreshFilter();UpdateStatus();
        }
        bool Match(object row)
        {
            var item=(Shot)row;
            return filter==0 || (filter==1 && item.When.Date==DateTime.Today) ||
                (filter==2 && item.Edited) || (filter==3 && item.Chosen);
        }
        void ChangeMany(Action operation)
        {
            changing=true;
            try{operation();}
            finally{changing=false;}
            if(filter==3)RefreshFilter();
            UpdateStatus();
        }
        void AddToday()
        {
            ChangeMany(()=>{foreach(var item in Items.Reverse())if(item.When.Date==DateTime.Today)item.Chosen=true;});
        }
        internal void SelectVisible(bool value)
        {
            // A bulk selection follows capture order. Individual clicks keep the user's chosen order.
            var targets=view.Cast<Shot>().Reverse().ToArray();
            ChangeMany(()=>{
                if(value) foreach(var item in targets) item.Chosen=false;
                foreach(var item in targets)item.Chosen=value;
            });
        }
        internal void ClearChosen()
        {
            ChangeMany(()=>{foreach(var item in Chosen.ToArray())item.Chosen=false;});
        }
        void UpdateStatus()
        {
            if(!initialized)return;
            bool any=Items.Count>0;
            Get<TextBlock>("HistoryCount").Text=List.Items.Count.ToString();
            Get<TextBlock>("HistoryTitle").Text=filterLabels[filter];
            Get<StackPanel>("NoHistory").Visibility=List.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
            Get<TextBlock>("HistoryEmptyText").Text=any?"暂无符合条件的截图":"暂无截图";
            Button("AllAgain").Visibility=filter==0?Visibility.Collapsed:Visibility.Visible;
            UI.SetIcon(Button("Snap"),"Capture",any?"再截一张":"开始截图","拖动框选，松开截图",20);
            Button("Snap").ToolTip=settings.KeyConflict?"请在设置中换一个快捷键":settings.CaptureKey.Text;
            int n=Chosen.Count;
            var select=Get<CheckBox>("SelectAll");
            select.IsEnabled=List.Items.Count>0;
            select.IsChecked=List.Items.Count>0 && view.Cast<Shot>().All(s=>s.Chosen || s.Broken);
            var deletePicked=Button("DeletePicked");
            deletePicked.IsEnabled=n>0;
            deletePicked.ToolTip=n>0?"一键删除已勾选的 "+n+" 张截图（可撤回）":"请先勾选要删除的截图";
            AutomationProperties.SetName(deletePicked,n>0?"删除所选 ("+n+")":"删除所选");
            Button("Uncheck").IsEnabled=n!=0;
            Button("Uncheck").Content=n==0?"已选 0 张":"取消勾选";
            Button("Send").IsEnabled=n>0;
            UI.SetIcon(Button("Send"),"Send",n==0?"发送所选":"发送所选  ("+n+")","确认图片和顺序，再选择分享或复制",18);
            Button("Filter").SetResourceReference(Control.ForegroundProperty,filter==0?"Quiet":"Green");
            var selected=List.SelectedItem as Shot;
            bool broken=selected!=null && selected.Broken;
            Get<TextBlock>("EmptyTitle").Text=broken?"这条记录无法打开":any && filter!=0?"此筛选下暂无截图":"截下这一刻";
            Get<TextBlock>("EmptyHint").Text=broken?"原图或编辑记录缺失，已阻止输出这张图。":
                any && filter!=0?"切换筛选条件或继续截图。":"拖动框选截图，横划一行文字即可提取。";
            UpdateTrashBadge();
            UpdateUndoBar();
        }
        int SafeTrashCount()
        {
            try{return store.TrashCount();}
            catch(Exception){return 0;}
        }
        void UpdateTrashBadge()
        {
            int trashed=SafeTrashCount();
            var btn=Button("TrashHistory");
            var badge=Get<Border>("TrashBadge");
            var countText=Get<TextBlock>("TrashBadgeText");
            if(trashed>0)
            {
                countText.Text=trashed>99?"99+":trashed.ToString();
                badge.Visibility=Visibility.Visible;
                string label="历史删除 ("+trashed+")";
                btn.ToolTip=label;
                AutomationProperties.SetName(btn,label);
                btn.SetResourceReference(Control.ForegroundProperty,"Ink");
            }
            else
            {
                badge.Visibility=Visibility.Collapsed;
                btn.ToolTip="历史删除";
                AutomationProperties.SetName(btn,"历史删除");
                btn.SetResourceReference(Control.ForegroundProperty,"Quiet");
            }
        }
        void UpdateUndoBar()
        {
            var bar=Get<Border>("UndoDeleteBar");
            if(deletedStack.Count==0)
            {
                bar.Visibility=Visibility.Collapsed;
                return;
            }
            var top=deletedStack[deletedStack.Count-1];
            Get<TextBlock>("UndoDeleteText").Text="已删除 "+top.Ids.Count+" 张";
            Button("UndoDelete").ToolTip=deletedStack.Count>1
                ?"撤回上一次删除（还可撤回 "+deletedStack.Count+" 步）"
                :"撤回上一次删除";
            bar.Visibility=Visibility.Visible;
        }
        void ItemButtonClick(object sender,RoutedEventArgs e)
        {
            var button=e.OriginalSource as Button;
            if(button==null || button.Name!="DeleteItem")return;
            e.Handled=true;
            var item=button.DataContext as Shot;
            if(item!=null)DeleteShots(new[]{item});
        }
        internal void DeleteShots(IList<Shot> targets)
        {
            var list=targets==null?null:targets.Where(s=>s!=null && Items.Contains(s)).Distinct().ToList();
            if(list==null || list.Count==0)return;
            Modal(()=>{
                EndTyping(true);Pad.Cancel();
                var active=List.SelectedItem as Shot;
                int previous=List.SelectedIndex;
                var moved=new List<string>();
                int failed=0;
                changing=true;
                try
                {
                    foreach(var item in list)
                    {
                        if(!Items.Contains(item))continue;
                        try{store.MoveToTrash(item);}
                        catch(Exception){failed++;continue;}
                        moved.Add(item.Id);
                        item.Chosen=false;Chosen.Remove(item);item.PropertyChanged-=ShotChanged;Items.Remove(item);
                    }
                    if(Current!=null && !Items.Contains(Current))ReleasePhoto();
                    if(active!=null && List.Items.Contains(active))List.SelectedItem=active;
                    else List.SelectedIndex=Math.Max(-1,Math.Min(previous,List.Items.Count-1));
                }
                finally{changing=false;}
                OpenPhoto(List.SelectedItem as Shot);
                if(moved.Count>0)deletedStack.Add(new DeleteBatch(moved));
                UpdateStatus();
                if(failed>0)Notify(failed+" 张图片未能删除");
            });
        }
        void InsertRestored(IList<Shot> restored)
        {
            if(restored==null || restored.Count==0)return;
            EndTyping(true);Pad.Cancel();
            Shot focus=null;
            changing=true;
            try
            {
                var added=new List<Shot>();
                foreach(var shot in restored)
                {
                    if(shot==null)continue;
                    var existing=Items.FirstOrDefault(x=>String.Equals(x.Id,shot.Id,StringComparison.OrdinalIgnoreCase));
                    if(existing!=null){added.Add(existing);continue;}
                    shot.PropertyChanged+=ShotChanged;
                    int index=0;
                    while(index<Items.Count && StringComparer.Ordinal.Compare(Items[index].Id,shot.Id)>0)index++;
                    Items.Insert(index,shot);
                    added.Add(shot);
                }
                if(filter!=0 && !added.Any(Match))filter=0;
                view.Refresh();
                focus=added.OrderByDescending(s=>s.Id,StringComparer.Ordinal).FirstOrDefault(s=>List.Items.Contains(s));
                if(focus!=null)List.SelectedItem=focus;
            }
            finally{changing=false;}
            if(focus!=null)
            {
                OpenPhoto(focus);
                List.ScrollIntoView(focus);
            }
            UpdateStatus();
        }
        internal void UndoLastDelete()
        {
            if(deletedStack.Count==0)return;
            Modal(()=>{
                EndTyping(true);Pad.Cancel();
                var batch=deletedStack[deletedStack.Count-1];
                deletedStack.RemoveAt(deletedStack.Count-1);
                var restored=new List<Shot>();
                int failed=0;
                foreach(var id in batch.Ids)
                {
                    try
                    {
                        var shot=store.RestoreFromTrash(id);
                        if(shot!=null)restored.Add(shot);
                    }
                    catch(DirectoryNotFoundException){}
                    catch(Exception){failed++;}
                }
                if(restored.Count>0)InsertRestored(restored);
                else UpdateStatus();
                if(failed>0)Notify(failed+" 张截图未能撤回");
                else if(restored.Count>0)Notify(restored.Count==1?"已撤回删除":"已撤回 "+restored.Count+" 张截图");
                else Notify("没有可撤回的截图");
            });
        }
        internal void DismissUndo()
        {
            deletedStack.Clear();
            UpdateUndoBar();
        }
        internal void PruneUndoIds(IEnumerable<string> ids)
        {
            if(ids==null)return;
            var set=new HashSet<string>(ids,StringComparer.OrdinalIgnoreCase);
            if(set.Count==0)return;
            for(int i=deletedStack.Count-1;i>=0;i--)
            {
                deletedStack[i].Ids.RemoveAll(id=>set.Contains(id));
                if(deletedStack[i].Ids.Count==0)deletedStack.RemoveAt(i);
            }
            UpdateUndoBar();
        }
        internal TrashDialog CreateTrashDialog()
        {
            return new TrashDialog(Win,store,
                restored=>{
                    PruneUndoIds(new[]{restored.Id});
                    InsertRestored(new[]{restored});
                    Notify("已恢复截图");
                },
                deletedId=>{
                    PruneUndoIds(new[]{deletedId});
                    UpdateTrashBadge();
                },
                ()=>{
                    deletedStack.Clear();
                    UpdateUndoBar();
                    UpdateTrashBadge();
                });
        }
        void OpenTrash()
        {
            EndTyping(true);Pad.Cancel();
            Modal(()=>{
                var dialog=CreateTrashDialog();
                dialog.Open();
                if(Quitting || !Win.IsLoaded || Win.Dispatcher.HasShutdownStarted)return;
                UpdateStatus();
            });
        }
        void ShowReview()
        {
            if(Chosen.Count==0)return;
            EndTyping(true);
            Modal(()=>{
                var review=new Review(Win,outbox,Chosen,s=>s.Chosen=false);
                review.Open();
                if(review.Successful){ClearChosen();Notify(review.Result);}
            });
        }
    }
}
