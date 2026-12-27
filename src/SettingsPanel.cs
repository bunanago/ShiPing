using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ShiPing
{
    internal sealed class SettingsPanel
    {
        readonly Sheet sheet;
        readonly Preferences prefs;
        readonly Outbox outgoing;
        readonly HistoryStore history;
        readonly Func<Shortcut,bool> rebind,bindVideo;
        readonly Button shortcut=new Button{Style=UI.Style("Outline"),MinWidth=153};
        readonly Button videoKey=new Button{Style=UI.Style("Outline"),MinWidth=153};
        readonly Button rate30=new Button{Style=UI.Style("Base"),Content="30 帧"};
        readonly Button rate60=new Button{Style=UI.Style("Base"),Content="60 帧"};
        readonly CheckBox start=new CheckBox{Content="登录 Windows 后在后台运行",FontSize=14};
        readonly CheckBox sound=new CheckBox{Content="录入系统声音",FontSize=14};
        readonly TextBlock path=UI.Label("",13,false,"Ink");
        readonly StackPanel content=new StackPanel{Margin=new Thickness(0,0,5,0)};
        public bool ExitRequested;
        public Window Window { get{return sheet.Win;} }
        public SettingsPanel(Window parent,Preferences settings,Outbox outbox,HistoryStore store,Func<Shortcut,bool> change,
            Func<Shortcut,bool> movieKey=null,bool recording=false)
        {
            prefs=settings;outgoing=outbox;history=store;rebind=change;bindVideo=movieKey??(s=>false);
            sheet=new Sheet(parent,"设置","Settings",562,675);
            sheet.Body.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var keys=new Grid();
            keys.ColumnDefinitions.Add(new ColumnDefinition());keys.ColumnDefinitions.Add(new ColumnDefinition());
            AddKey(keys,"截图",shortcut,0);AddKey(keys,"录屏",videoKey,1);
            content.Children.Add(keys);
            shortcut.Click+=delegate{new KeyRecorder(sheet.Win,prefs.CaptureKey,rebind).Open();RefreshShortcut();};
            videoKey.Click+=delegate{new KeyRecorder(sheet.Win,prefs.RecordKey,bindVideo,true).Open();RefreshShortcut();};
            RefreshShortcut();
            Description("若与游戏操作或输入大写字母冲突，点击上方按键即可修改或停用。");
            start.Margin=new Thickness(0,10,0,0);
            start.IsChecked=prefs.LaunchAtLogin;
            start.Click+=delegate{
                try
                {
                    bool on=start.IsChecked==true;
                    LoginStart.Set(on);prefs.LaunchAtLogin=on;prefs.Initialized=true;prefs.Save();
                }
                catch(Exception ex){start.IsChecked=LoginStart.Registered;UI.Error(sheet.Win,ex);}
            };
            content.Children.Add(start);
            Rule();
            var options=new DockPanel();
            var rates=new StackPanel{Orientation=Orientation.Horizontal};
            rate30.Click+=delegate{SaveRate(30);};rate60.Click+=delegate{SaveRate(60);};
            rate30.Width=67;rate60.Width=67;rates.Children.Add(rate30);rates.Children.Add(rate60);
            var box=new Border{Child=rates,CornerRadius=new CornerRadius(8),Padding=new Thickness(3)};
            box.SetResourceReference(Border.BackgroundProperty,"Surface");
            DockPanel.SetDock(box,Dock.Right);options.Children.Add(box);
            options.Children.Add(UI.Label("屏幕录制",14,true,"Ink"));
            content.Children.Add(options);RefreshRate();
            sound.IsChecked=prefs.RecordSound;
            sound.Margin=new Thickness(0,4,0,0);
            sound.Click+=delegate{
                bool previous=prefs.RecordSound;
                try{prefs.RecordSound=sound.IsChecked==true;prefs.Save();}
                catch(Exception ex){prefs.RecordSound=previous;sound.IsChecked=previous;UI.Error(sheet.Win,ex);}
            };
            content.Children.Add(sound);
            Description("录制鼠标所在屏幕，最高 1080p。声音来自默认播放设备，麦克风关闭。");
            Rule();
            var storage=new DockPanel();
            var modify=UI.ActionButton("更改位置","Folder","Outline",ChangeFolder);
            DockPanel.SetDock(modify,Dock.Right);storage.Children.Add(modify);
            storage.Children.Add(UI.Label("保存位置",14,true,"Ink"));
            content.Children.Add(storage);
            path.TextWrapping=TextWrapping.NoWrap;path.TextTrimming=TextTrimming.CharacterEllipsis;
            path.Margin=new Thickness(0,5,0,2);content.Children.Add(path);ShowFolder();
            Description("PNG、MP4 和可撤销的原图记录分开存放。分享缓存会在 24 小时后清理。");
            var actions=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,0)};
            AddFolder(actions,"截图文件","Photo",()=>history.Pictures);
            AddFolder(actions,"录屏文件","Video",()=>history.Movies);
            var purge=UI.ActionButton("清理分享缓存",null,"Base",()=>{
                if(!UI.Confirm(sheet.Win,"清理后，之前复制的多张图片可能无法粘贴。截图和录屏会保留。是否继续？"))return;
                try{outgoing.Purge(true);MessageBox.Show(sheet.Win,"分享缓存已清理。","拾屏");}
                catch(Exception ex){UI.Error(sheet.Win,ex);}
            });
            actions.Children.Add(purge);content.Children.Add(actions);
            Rule();
            string languages;
            try{languages=String.Join("、",LocalOcr.Installed());}catch(Exception){languages="";}
            var bottom=new DockPanel();
            var lang=UI.ActionButton("语言设置","Settings","Base",()=>{
                try{Sheet.OpenPath("ms-settings:regionlanguage");}catch(Exception ex){UI.Error(sheet.Win,ex);}
            });
            lang.SetResourceReference(Control.ForegroundProperty,"Green");
            DockPanel.SetDock(lang,Dock.Right);bottom.Children.Add(lang);
            bottom.Children.Add(UI.Label("离线文字识别",14,true,"Ink"));content.Children.Add(bottom);
            Description(String.IsNullOrEmpty(languages)?"请在 Windows 语言设置中添加文字识别组件。":"已安装  "+languages);
            var quit=UI.ActionButton("退出拾屏","Power","Base",()=>{ExitRequested=true;sheet.Win.Close();});
            quit.SetResourceReference(Control.ForegroundProperty,"DangerInk");
            DockPanel.SetDock(quit,Dock.Left);sheet.Footer.Children.Add(quit);
            var version=UI.Label("v"+typeof(SettingsPanel).Assembly.GetName().Version.ToString(3),12,false,"Minor");
            version.Margin=new Thickness(9,0,0,0);
            DockPanel.SetDock(version,Dock.Left);sheet.Footer.Children.Add(version);
            sheet.Add("完成",null,"Primary",()=>sheet.Win.Close());
            if(recording)
            {
                modify.IsEnabled=false;modify.ToolTip="录屏结束后可以更换位置";
                sound.IsEnabled=box.IsEnabled=videoKey.IsEnabled=false;
            }
        }
        public void Open(){sheet.Win.ShowDialog();}
        static void AddKey(Grid grid,string name,Button key,int column)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            var label=UI.Label(name,14,true,"Ink");label.Margin=new Thickness(0,0,14,0);
            row.Children.Add(label);row.Children.Add(key);Grid.SetColumn(row,column);grid.Children.Add(row);
        }
        void AddFolder(StackPanel actions,string label,string icon,Func<string> pathOf)
        {
            var b=UI.ActionButton(label,icon,"Outline",()=>{
                try{history.OutputFiles.Flush();history.Ensure();Sheet.OpenPath(pathOf());}catch(Exception ex){UI.Error(sheet.Win,ex);}
            });
            b.Margin=new Thickness(0,0,9,0);actions.Children.Add(b);
        }
        void ShowFolder(){path.Text=history.Home;path.ToolTip=history.Home;}
        void ChangeFolder()
        {
            new LocationDialog(sheet.Win,prefs,history).Open();
            if(sheet.Win.IsLoaded && !sheet.Win.Dispatcher.HasShutdownStarted)ShowFolder();
        }
        void SaveRate(int fps)
        {
            int old=prefs.FrameRate;
            try{prefs.FrameRate=fps;prefs.Save();RefreshRate();}
            catch(Exception ex){prefs.FrameRate=old;UI.Error(sheet.Win,ex);}
        }
        void RefreshRate()
        {
            foreach(var button in new[]{rate30,rate60})
            {
                bool on=(button==rate60)==(prefs.FrameRate==60);
                button.SetResourceReference(Control.ForegroundProperty,on?"Green":"Quiet");
                button.SetResourceReference(Control.BackgroundProperty,on?"Pale":"Surface");
            }
        }
        void Rule()
        {
            var line=new Border{Height=1,Margin=new Thickness(0,15,0,14)};
            line.SetResourceReference(Border.BackgroundProperty,"Rule");content.Children.Add(line);
        }
        void Description(string text)
        {
            var desc=UI.Label(text,12,false,"Quiet");desc.LineHeight=20;desc.Margin=new Thickness(0,5,3,0);
            content.Children.Add(desc);
        }
        void RefreshShortcut()
        {
            UI.SetIcon(shortcut,"Pen",prefs.CaptureKey.Text,"修改截图快捷键",15);
            shortcut.SetResourceReference(Control.ForegroundProperty,prefs.KeyConflict?"DangerInk":"Green");
            UI.SetIcon(videoKey,"Pen",prefs.RecordKey.Text,"修改录屏快捷键",15);
            videoKey.SetResourceReference(Control.ForegroundProperty,prefs.MovieConflict?"DangerInk":"Green");
        }
    }
}
