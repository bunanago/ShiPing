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

    internal sealed class CaptureFlowOutcome
    {
        public readonly List<Shot> SavedShots=new List<Shot>();
        public readonly List<PinWindow> CreatedPins=new List<PinWindow>();
        public InlineEditorWindow OpenedEditor {get;set;}
        public bool OpenedOcr {get;set;}
        public Shot PrimaryShot {get;set;}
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
        readonly Forms.ToolStripMenuItem closePinsItem;
        readonly Forms.ToolStripMenuItem resetClipItem;
        readonly Forms.ToolStripSeparator pinSep;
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
            closePinsItem=new Forms.ToolStripMenuItem("关闭所有置顶",null,delegate{Post(CloseAllPins);});
            resetClipItem=new Forms.ToolStripMenuItem("重置连截剪贴板",null,delegate{Post(ResetClipBatch);});
            pinSep=new Forms.ToolStripSeparator();
            menu.Items.Add(closePinsItem);
            menu.Items.Add(resetClipItem);
            menu.Items.Add(pinSep);
            menu.Items.Add("打开拾屏",null,delegate{Post(Show);});
            menu.Items.Add("设置",null,delegate{Post(()=>{Show();if(shell!=null && !capturing && !shell.Blocked)shell.Settings();});});
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出拾屏",null,delegate{Post(Exit);});
            menu.Opening+=delegate{UpdatePinTrayMenu();};
            PinManager.Shared.Changed+=PinsChanged;
            PinManager.Shared.OpenMainWindow=()=>Post(Show);
            ClipBatch.Shared.Changed+=ClipBatchChanged;
            ClipBatch.Shared.OpenMainWindow=()=>Post(Show);
            UpdatePinTrayMenu();
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ShiPing.ico")) icon=new Icon(stream,new System.Drawing.Size(32,32));
            tray=new Forms.NotifyIcon{Icon=icon,ContextMenuStrip=menu,Text="拾屏",Visible=true};
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Post(Show);};
            tray.BalloonTipClicked+=delegate{Post(()=>{if(videoTip)OpenMovies();else Show();});};
            upkeep=new DispatcherTimer{Interval=TimeSpan.FromHours(1)};
            upkeep.Tick+=delegate{Purge();};upkeep.Start();
            release=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
            release.Tick+=delegate{release.Stop();if(!capturing && shell!=null && !shell.Win.IsVisible)GC.Collect(2,GCCollectionMode.Optimized);};
            app.SessionEnding+=delegate{
                quitting=true;
                if(recorder!=null)recorder.Stop();
                InlineEditorWindow.CloseAll();
                ClipBatch.Shared.CloseToast();
                PinManager.Shared.CloseAll();
                if(shell!=null){shell.Quitting=true;shell.EndTyping(true);}
            };
        }
        internal static void SyncPinTrayMenu(Forms.ToolStripItem item,Forms.ToolStripItem separator,PinManager manager)
        {
            if(item==null)return;
            int n=manager==null?0:manager.Count;
            bool any=n>0;
            item.Available=any;
            if(separator!=null)separator.Available=any;
            if(any)item.Text="关闭所有置顶 ("+n+")";
        }
        internal static void SyncClipTrayMenu(Forms.ToolStripItem item,ClipBatch batch)
        {
            if(item==null)return;
            int n=batch==null?0:batch.Count;
            bool multi=n>1;
            item.Available=multi;
            if(multi)item.Text="重置连截剪贴板 ("+n+" 张)";
        }
        void PinsChanged(object sender,EventArgs e)
        {
            if(quitting)return;
            if(app.Dispatcher.CheckAccess()) UpdatePinTrayMenu();
            else Post(UpdatePinTrayMenu);
        }
        void ClipBatchChanged(object sender,EventArgs e)
        {
            if(quitting)return;
            if(app.Dispatcher.CheckAccess()) UpdatePinTrayMenu();
            else Post(UpdatePinTrayMenu);
        }
        void UpdatePinTrayMenu()
        {
            if(quitting)return;
            SyncPinTrayMenu(closePinsItem,null,PinManager.Shared);
            SyncClipTrayMenu(resetClipItem,ClipBatch.Shared);
            if(pinSep!=null)pinSep.Available=closePinsItem.Available || resetClipItem.Available;
        }
        void CloseAllPins()
        {
            PinManager.Shared.CloseAll();
            UpdatePinTrayMenu();
        }
        void ResetClipBatch()
        {
            ClipBatch.Shared.Reset(true);
            UpdatePinTrayMenu();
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
            try{ClipBatch.Shared.PurgeStaging(TimeSpan.FromHours(24));}catch(IOException){}catch(UnauthorizedAccessException){}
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
        internal static CaptureFlowOutcome ApplyCaptureResult(
            CaptureResult result,
            HistoryStore store,
            Preferences prefs,
            ClipBatch batch,
            PinManager pins,
            Shell shell,
            Action<Bitmap> openOcr=null,
            Func<HistoryStore,Shot,Rect,ClipBatch,PinManager,Action<Shot>,InlineEditorWindow> openInlineEditor=null)
        {
            var outcome=new CaptureFlowOutcome();
            if(result==null || !result.HasAny)return outcome;
            if(pins!=null && pins.HiddenForCapture)
            {
                pins.SetHiddenForCapture(false);
                pins.RestoreTopmostAll();
            }

            if(result.PinnedCaptures.Count>0)
            {
                var pinnedShots=new List<Shot>();
                for(int i=0;i<result.PinnedCaptures.Count;i++)
                {
                    var item=result.PinnedCaptures[i];
                    if(item==null || item.Image==null)continue;
                    var shot=store.Create(item.Image);
                    pinnedShots.Add(shot);
                    outcome.SavedShots.Add(shot);
                    if(batch!=null) batch.RecordCapture(shot,item.Image,null,false);
                    if(pins!=null)
                    {
                        var centerDip=DesktopCapture.ScreenCenterPxToDip(item.ScreenBoundsPx);
                        var pin=pins.Pin(Pixels.Source(item.Image),shot.FileLabel,shot.Id,centerDip);
                        if(pin!=null) outcome.CreatedPins.Add(pin);
                    }
                }
                if(shell!=null && pinnedShots.Count>0)
                    shell.SyncCapturedSilent(pinnedShots);
                if(result.Image==null && batch!=null && outcome.CreatedPins.Count>0)
                {
                    int pinnedCount=outcome.CreatedPins.Count;
                    string msg=batch.Count>pinnedCount
                        ? "已置顶 "+pinnedCount+" 张并复制到剪贴板（共 "+batch.Count+" 张）"
                        : "已置顶 "+pinnedCount+" 张并复制到剪贴板";
                    batch.ShowToast(msg);
                }
            }

            if(result.Image!=null)
            {
                var primary=store.Create(result.Image);
                outcome.PrimaryShot=primary;
                outcome.SavedShots.Add(primary);
                if(shell!=null) shell.SyncCapturedSilent(new[]{primary});

                if(result.Action==CaptureAction.InlineEdit)
                {
                    Rect rectDip=DesktopCapture.ScreenRectPxToDip(result.ScreenBoundsPx);
                    Action<Shot> onPersisted=delegate(Shot edited){
                        if(shell!=null) shell.SyncEditedSilent(edited);
                    };
                    if(openInlineEditor!=null)
                    {
                        outcome.OpenedEditor=openInlineEditor(store,primary,rectDip,batch,pins,onPersisted);
                    }
                    else
                    {
                        var editor=new InlineEditorWindow(store,primary,rectDip,batch,pins,onPersisted);
                        editor.Show();
                        editor.Activate();
                        outcome.OpenedEditor=editor;
                    }
                }
                else if(result.Action==CaptureAction.TextOcr || result.Recognize)
                {
                    outcome.OpenedOcr=true;
                    if(openOcr!=null)
                    {
                        openOcr(result.Image);
                    }
                    else if(shell!=null && shell.Win.IsVisible)
                    {
                        shell.OpenOcrFromCapture(result.Image);
                    }
                    else
                    {
                        var reader=new Recognition(null,prefs,result.Image,true);
                        reader.Window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
                        reader.Window.ShowInTaskbar=true;
                        reader.Open();
                        if(reader.Copied && batch!=null) batch.ShowToast("文字已复制");
                    }
                }
                else
                {
                    if(batch!=null)
                    {
                        if(outcome.CreatedPins.Count>0)
                        {
                            int total=batch.RecordCapture(primary,result.Image,null,false);
                            batch.ShowToast("已置顶 "+outcome.CreatedPins.Count+" 张 · 剪贴板共 "+total+" 张");
                        }
                        else
                        {
                            batch.RecordCapture(primary,result.Image);
                        }
                    }
                }
            }
            return outcome;
        }
        bool OpenCaptureOcr(Bitmap image)
        {
            if(image==null || quitting)return false;
            if(shell!=null && shell.Win.IsVisible)
                return shell.OpenOcrFromCapture(image);
            var reader=new Recognition(null,settings,image,true);
            reader.Window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            reader.Window.ShowInTaskbar=true;
            reader.Open();
            if(quitting)return false;
            if(reader.Copied) ClipBatch.Shared.ShowToast("文字已复制");
            return reader.Retry;
        }
        async void Take(CaptureMode mode)
        {
            if(capturing || quitting || (shell!=null && shell.Blocked))return;
            capturing=true;
            bool hidShell=shell!=null && shell.Win.IsVisible && shell.Win.WindowState!=WindowState.Minimized && shell.Win.IsActive;
            bool restoreShell=hidShell;
            bool hidPins=PinManager.Shared.Count>0;
            var display=Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            CaptureResult captured=null;
            bool retryOcr=false;
            try
            {
                if(shell!=null)
                {
                    shell.EndTyping(true);shell.Pad.Cancel();
                    if(hidShell)shell.Win.Hide();
                }
                if(hidPins) PinManager.Shared.SetHiddenForCapture(true);
                await Task.Delay(mode==CaptureMode.Delayed?3000:((hidShell || hidPins)?155:85));
                if(quitting)return;
                if(!hidPins && PinManager.Shared.Count>0)
                {
                    hidPins=true;
                    PinManager.Shared.SetHiddenForCapture(true);
                    await Task.Delay(155);
                    if(quitting)return;
                }
                captured=DesktopCapture.CaptureSession(mode,display);
                if(quitting || captured==null || !captured.HasAny)return;
                // Nothing is persisted unless the user completes a selection; completed captures never pop up hidden Shell.
                restoreShell=false;
            }
            catch(Exception ex){UI.Error(null,ex);return;}
            finally
            {
                if(!quitting)
                {
                    if(hidPins || PinManager.Shared.HiddenForCapture)
                        PinManager.Shared.SetHiddenForCapture(false);
                    PinManager.Shared.RestoreTopmostAll();
                }
                if(restoreShell && !quitting && shell!=null) shell.Show();
                if(captured==null || !captured.HasAny || quitting)
                {
                    if(captured!=null){captured.Dispose();captured=null;}
                    capturing=false;
                }
            }

            try
            {
                using(captured)
                {
                    ApplyCaptureResult(captured,history,settings,ClipBatch.Shared,PinManager.Shared,shell,
                        ocrBmp=>{retryOcr=OpenCaptureOcr(ocrBmp);});
                }
            }
            catch(Exception ex){UI.Error(null,ex);}
            finally
            {
                capturing=false;
                if(retryOcr && !quitting) Post(()=>Take(CaptureMode.Text));
            }
        }
        void Exit()
        {
            if(capturing || quitting || (shell!=null && shell.Blocked))return;
            if(recorder!=null){exitAfterRecording=true;StopMovie();return;}
            quitting=true;
            InlineEditorWindow.CloseAll();
            ClipBatch.Shared.CloseToast();
            PinManager.Shared.CloseAll();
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
            PinManager.Shared.Changed-=PinsChanged;
            PinManager.Shared.OpenMainWindow=null;
            ClipBatch.Shared.Changed-=ClipBatchChanged;
            ClipBatch.Shared.OpenMainWindow=null;
            if(!app.Dispatcher.HasShutdownStarted && !app.Dispatcher.HasShutdownFinished)
            {
                try{InlineEditorWindow.CloseAll();}catch(Exception){}
                try{ClipBatch.Shared.CloseToast();}catch(Exception){}
                try{PinManager.Shared.CloseAll();}catch(Exception){}
            }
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
