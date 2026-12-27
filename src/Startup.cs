using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal static class Startup
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                bool background=args.Any(a=>a.Equals("--background",StringComparison.OrdinalIgnoreCase));
                string channel=@"Local\ShiPing.ClipboardStudio."+WindowsIdentity.GetCurrent().User.Value;
                bool first;
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,channel,out first))
                {
                    if(!first)
                    {
                        if(!background)signal.Set();
                        return 0;
                    }
                    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    Forms.Application.EnableVisualStyles();
                    Forms.Application.SetCompatibleTextRenderingDefault(false);
                    using(var host=new DesktopApp(app,signal,Files.Home))
                    {
                        host.Run(background);
                        return app.Run();
                    }
                }
            }
            catch(Exception ex)
            {
                MessageBox.Show("拾屏未能启动。\n"+ex.GetBaseException().Message,"拾屏",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
    }

    internal sealed partial class DesktopApp:IDisposable
    {
        readonly Application app;
        readonly Preferences settings;
        readonly RegisteredWaitHandle wait;
        readonly HwndSource messages;
        readonly DispatcherTimer upkeep;
        readonly DispatcherTimer release;
        readonly HistoryStore history;
        readonly Outbox outgoing;
        readonly Forms.NotifyIcon tray;
        readonly Forms.ContextMenuStrip menu;
        readonly Icon icon;
        int hotId,movieId;
        Shortcut activeKey,activeMovie;
        readonly Forms.ToolStripItem movieItem;
        bool capturing,quitting;
        Shell shell;
        [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr window,int id,uint mods,uint vk);
        [DllImport("user32.dll",SetLastError=true)] static extern bool UnregisterHotKey(IntPtr window,int id);
        const int HotKeyMessage=0x312;

        public DesktopApp(Application application,EventWaitHandle signal,string home)
        {
            app=application;
            settings=Preferences.Load(home);
            UI.Load(settings.Night);
            history=new HistoryStore(settings.DataRoot,true);outgoing=new Outbox(history.Home,history);
            history.OutputFiles.Background=true;
            history.OutputFiles.Failed=message=>Post(()=>{if(shell!=null && shell.Win.IsVisible)shell.Notify(message);else TrayNotice(message,true);});
            messages=new HwndSource(new HwndSourceParameters("ShiPing.Commands"){Width=0,Height=0,WindowStyle=0});
            messages.AddHook(Messages);
            wait=ThreadPool.RegisterWaitForSingleObject(signal,delegate{Post(Show);},null,Timeout.Infinite,false);
            menu=new Forms.ContextMenuStrip();
            menu.Font=new Font("Microsoft YaHei UI",10f);
            menu.ShowImageMargin=false;
            menu.Items.Add("区域截图",null,delegate{Post(()=>Take(CaptureMode.Region));});
            menu.Items.Add("划词截图",null,delegate{Post(()=>Take(CaptureMode.Text));});
            menu.Items.Add("全屏截图",null,delegate{Post(()=>Take(CaptureMode.Screen));});
            menu.Items.Add("3 秒后框选",null,delegate{Post(()=>Take(CaptureMode.Delayed));});
            menu.Items.Add(new Forms.ToolStripSeparator());
            movieItem=menu.Items.Add("开始录屏",null,delegate{Post(()=>ToggleMovie(false));});
            menu.Items.Add("打开录屏文件夹",null,delegate{Post(OpenMovies);});
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("打开拾屏",null,delegate{Post(Show);});
            menu.Items.Add("设置",null,delegate{Post(()=>{Show();if(shell!=null && !capturing && !shell.Blocked)shell.Settings();});});
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出拾屏",null,delegate{Post(Exit);});
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ShiPing.ico")) icon=new Icon(stream,new System.Drawing.Size(32,32));
            tray=new Forms.NotifyIcon{Icon=icon,ContextMenuStrip=menu,Text="拾屏",Visible=true};
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Post(Show);};
            tray.BalloonTipClicked+=delegate{Post(()=>{if(videoTip)OpenMovies();else Show();});};
            upkeep=new DispatcherTimer{Interval=TimeSpan.FromHours(1)};
            upkeep.Tick+=delegate{Purge();};upkeep.Start();
            release=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
            release.Tick+=delegate{release.Stop();if(!capturing && shell!=null && !shell.Win.IsVisible)GC.Collect(2,GCCollectionMode.Optimized);};
            app.SessionEnding+=delegate{quitting=true;if(recorder!=null)recorder.Stop();if(shell!=null){shell.Quitting=true;shell.EndTyping(true);}};
        }
        void Post(Action action)
        {
            if(!quitting && !app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(action,DispatcherPriority.Normal);
        }
        public void Run(bool background)
        {
            string warning=null;
            try{settings.Initialize(background);}catch(Exception ex){warning="暂时无法设置开机启动。"+ex.Message;}
            try{history.Ensure();}catch(Exception){warning="保存位置不可用，请在设置中更换目录或重新连接磁盘。";}
            var requested=settings.CaptureKey;
            if(!Bind(requested,false))
            {
                settings.KeyConflict=true;
                warning=requested.Text+" 已被占用，请在设置中修改截图快捷键。";
            }
            if(!Bind(settings.RecordKey,false,true))
            {
                settings.MovieConflict=true;
                warning=settings.RecordKey.Text+" 已被占用，请在设置中修改录屏快捷键。";
            }
            UpdateTray();
            Purge();
            if(!background)Show();
            if(!String.IsNullOrEmpty(warning))
            {
                if(!background && shell!=null)shell.Notify(warning);
                else tray.ShowBalloonTip(4500,"拾屏",warning,Forms.ToolTipIcon.Info);
            }
        }
        void Purge()
        {
            try{outgoing.Purge(false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        IntPtr Messages(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if(msg==HotKeyMessage && hotId!=0 && wp.ToInt32()==hotId)
            {
                handled=true;
                if(!KeyRecorder.AcceptRegisteredKey(activeKey) && (shell==null || !shell.Blocked))
                    Post(()=>Take(CaptureMode.Region));
            }
            if(msg==HotKeyMessage && movieId!=0 && wp.ToInt32()==movieId)
            {
                handled=true;
                if(!KeyRecorder.AcceptRegisteredKey(activeMovie) && (recorder!=null || shell==null || !shell.Blocked))
                    Post(()=>ToggleMovie(false));
            }
            return IntPtr.Zero;
        }
        internal bool Bind(Shortcut key,bool save,bool video=false)
        {
            if(key==null || !key.Valid)return false;
            var current=video?activeMovie:activeKey;
            if(current!=null && current.Same(key))return true;
            if(key.Key!=0 && key.Same(video?activeKey:activeMovie))return false;
            int old=video?movieId:hotId;
            int first=video?8142:8140;
            int next=old==first?first+1:first;
            if(key.Key!=0 && !RegisterHotKey(messages.Handle,next,key.Modifiers|0x4000,key.Key))return false;
            var previous=video?settings.RecordKey:settings.CaptureKey;
            if(video)settings.RecordKey=key;else settings.CaptureKey=key;
            try{if(save)settings.Save();}
            catch
            {
                if(video)settings.RecordKey=previous;else settings.CaptureKey=previous;
                if(key.Key!=0)UnregisterHotKey(messages.Handle,next);
                throw;
            }
            if(old!=0)UnregisterHotKey(messages.Handle,old);
            if(video){movieId=key.Key==0?0:next;activeMovie=key;settings.MovieConflict=false;}
            else{hotId=key.Key==0?0:next;activeKey=key;settings.KeyConflict=false;}
            UpdateTray();
            if(shell!=null) shell.UpdateShortcut();
            return true;
        }
        void EnsureWindow()
        {
            if(shell!=null)return;
            shell=new Shell(history,outgoing,settings,Take,i=>Bind(i,true),Exit,i=>Bind(i,true,true),()=>ToggleMovie(true));
            shell.SetRecording(recorder!=null,recorder!=null && recorder.Stopping);
            app.MainWindow=shell.Win;
            shell.Win.IsVisibleChanged+=delegate{
                release.Stop();if(!quitting && !shell.Win.IsVisible)release.Start();
            };
        }
        void Show()
        {
            if(capturing || quitting)return;
            EnsureWindow();
            if(!shell.Blocked)shell.Show();
        }
        async void Take(CaptureMode mode)
        {
            if(capturing || quitting || (shell!=null && shell.Blocked))return;
            capturing=true;
            bool readText=false;
            bool restore=shell!=null && shell.Win.IsVisible && shell.Win.WindowState!=WindowState.Minimized;
            var display=Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            try
            {
                if(shell!=null)
                {
                    shell.EndTyping(true);shell.Pad.Cancel();
                    if(restore)shell.Win.Hide();
                }
                await Task.Delay(mode==CaptureMode.Delayed?3000:(restore?155:85));
                if(quitting)return;
                bool recognize;
                using(var image=DesktopCapture.Capture(mode,display,out recognize))
                {
                    if(image==null)return;
                    // Nothing is persisted unless the user explicitly completes a selection.
                    EnsureWindow();
                    var shot=await Task.Run(()=>history.Create(image));
                    if(quitting)return;
                    shell.AddCaptured(shot);
                    restore=true;
                    readText=recognize && shell.Current==shot;
                }
            }
            catch(Exception ex){UI.Error(null,ex);}
            finally
            {
                capturing=false;
                if(restore && !quitting && shell!=null)
                {
                    shell.Show();
                    if(readText)shell.ReadNewCapture();
                }
            }
        }
        void Exit()
        {
            if(capturing || quitting || (shell!=null && shell.Blocked))return;
            if(recorder!=null){exitAfterRecording=true;StopMovie();return;}
            quitting=true;
            if(shell!=null)
            {
                shell.EndTyping(true);shell.Quitting=true;
                try{shell.SaveWindow();}catch(Exception){}
                shell.ReleasePhoto();
            }
            tray.Visible=false;
            app.Shutdown();
        }
        public void Dispose()
        {
            quitting=true;
            if(recorder!=null)recorder.Stop();
            if(movieWork!=null)try{movieWork.Wait(4500);}catch(Exception){}
            history.OutputFiles.Flush();
            wait.Unregister(null);upkeep.Stop();release.Stop();
            if(hotId!=0) UnregisterHotKey(messages.Handle,hotId);
            if(movieId!=0) UnregisterHotKey(messages.Handle,movieId);
            messages.RemoveHook(Messages);messages.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();icon.Dispose();
        }
    }
}
