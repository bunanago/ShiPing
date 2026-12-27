using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using D=System.Drawing;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal sealed class RecordBar
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int w,int h,uint flags);
        readonly ScreenRecorder session;
        public readonly Window Win;
        readonly Button end;
        readonly FrameworkElement sound;
        readonly TextBlock timer;
        readonly DispatcherTimer tick;
        bool closing;
        public bool Excluded{get;private set;}
        public static string Time(TimeSpan elapsed)
        {
            return elapsed.TotalHours>=1?((int)elapsed.TotalHours).ToString("00")+":"+elapsed.ToString(@"mm\:ss"):elapsed.ToString(@"mm\:ss");
        }
        public RecordBar(ScreenRecorder recording,Action stop)
        {
            session=recording;
            Win=new Window{WindowStyle=WindowStyle.None,Title="正在录屏 · 拾屏",ResizeMode=ResizeMode.NoResize,
                ShowInTaskbar=false,ShowActivated=false,Topmost=true,Width=216,Height=49,
                WindowStartupLocation=WindowStartupLocation.Manual,Background=UI.Paint("#141E2C"),UseLayoutRounding=true};
            var bar=new DockPanel{Margin=new Thickness(14,0,9,0),LastChildFill=false};
            Win.Content=new Border{Child=bar,BorderThickness=new Thickness(1),BorderBrush=UI.Paint("#3C4B5C")};
            bar.Children.Add(new System.Windows.Shapes.Ellipse{Width=10,Height=10,Fill=UI.Paint("#FF5B74"),Margin=new Thickness(0,0,9,0)});
            timer=UI.Label("准备中",14,true,"Ink");timer.Width=68;timer.Foreground=Brushes.White;
            timer.FontFamily=new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            bar.Children.Add(timer);
            sound=UI.Symbol(recording.HasSound?"Audio":"Silent",17);
            sound.VerticalAlignment=VerticalAlignment.Center;
            sound.Margin=new Thickness(1,0,0,0);bar.Children.Add(sound);
            end=UI.ActionButton("停止","Stop","Base",stop);
            end.Background=UI.Paint("#502838");end.Foreground=UI.Paint("#FFA1AF");end.FontWeight=FontWeights.SemiBold;
            end.MinHeight=31;end.Padding=new Thickness(7,3,7,3);end.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(end,Dock.Right);bar.Children.Add(end);
            bar.MouseLeftButtonDown+=delegate{if(!end.IsMouseOver && Mouse.LeftButton==MouseButtonState.Pressed)Win.DragMove();};
            Win.SourceInitialized+=delegate{
                UI.Round(Win);
                Excluded=SetWindowDisplayAffinity(new WindowInteropHelper(Win).Handle,0x11);
            };
            Win.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                if(!closing){e.Cancel=true;stop();}
            };
            tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(240)};
            tick.Tick+=delegate{Refresh();};Refresh();
        }
        void Refresh()
        {
            timer.Text=session.Stopping?"保存中":session.Started?Time(session.Elapsed):"准备中";
            end.IsEnabled=!session.Stopping;
            sound.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
                UI.Paint(session.HasSound?(session.SoundAvailable?"#69ECCF":"#FFB86E"):"#B5C3D3"));
            sound.ToolTip=!session.HasSound?"未录入声音":session.SoundAvailable?"正在录入系统声音":"正在连接播放设备";
        }
        public void Show(D.Rectangle work)
        {
            var handle=new WindowInteropHelper(Win).EnsureHandle();
            SetWindowPos(handle,IntPtr.Zero,work.Left+24,work.Top+18,0,0,0x15);
            Win.Show();
            var dpi=VisualTreeHelper.GetDpi(Win);
            SetWindowPos(handle,IntPtr.Zero,work.Right-(int)((Win.Width+22)*dpi.DpiScaleX),
                work.Top+(int)(16*dpi.DpiScaleY),0,0,0x15);
            tick.Start();
        }
        public void Close(){tick.Stop();closing=true;Win.Close();}
    }

    internal sealed partial class DesktopApp
    {
        ScreenRecorder recorder;
        RecordBar indicator;
        Task<RecordingResult> movieWork;
        bool exitAfterRecording,videoTip;
        void TrayNotice(string text,bool error)
        {
            if(quitting)return;
            videoTip=!error;
            tray.ShowBalloonTip(5000,"拾屏",text,error?Forms.ToolTipIcon.Warning:Forms.ToolTipIcon.Info);
        }
        void UpdateTray()
        {
            bool recording=recorder!=null;
            string a=hotId==0?"":"    "+activeKey.Text;
            string b=movieId==0?"":"    "+activeMovie.Text;
            menu.Items[0].Text="区域截图"+a;
            movieItem.Text=(recording?"停止录屏":"开始录屏")+b;
            movieItem.Enabled=!recording || !recorder.Stopping;
            var caption=recording?"正在录屏 · "+(movieId==0?"右键托盘可停止":activeMovie.Text+" 停止"):
                "拾屏"+(hotId!=0?"  ·  "+activeKey.Text+" 截图":"")+(movieId!=0?"  ·  "+activeMovie.Text+" 录屏":"");
            tray.Text=caption.Length<=63?caption:"拾屏 · 单击打开";
            if(shell!=null)shell.SetRecording(recording,recording && recorder.Stopping);
        }
        void OpenMovies()
        {
            try{history.Ensure();Sheet.OpenPath(history.Movies);}
            catch(Exception ex){UI.Error(null,ex);}
        }
        void StopMovie()
        {
            if(recorder==null)return;
            recorder.Stop();UpdateTray();
        }
        async void ToggleMovie(bool fromButton)
        {
            if(quitting)return;
            if(recorder!=null){StopMovie();return;}
            if(capturing || (shell!=null && shell.Blocked))return;
            var point=Forms.Cursor.Position;
            var display=Forms.Screen.FromPoint(point);
            bool restore=shell!=null && shell.Win.IsVisible && shell.Win.WindowState!=WindowState.Minimized &&
                (fromButton || shell.Win.IsActive);
            RecordingResult result=null;
            Exception failure=null;
            try
            {
                history.Ensure();
                recorder=new ScreenRecorder(DesktopFrames.Monitor(point),false,history.Movies,settings.RecordSound,settings.FrameRate);
                if(restore)shell.HideToTray();
                UpdateTray();
                indicator=new RecordBar(recorder,StopMovie);
                indicator.Show(display.WorkingArea);
                await Task.Delay(restore?160:70);
                if(quitting || recorder.Stopping)return;
                movieWork=recorder.RunAsync();
                result=await movieWork;
            }
            catch(Exception ex){failure=ex;}
            finally
            {
                if(indicator!=null){indicator.Close();indicator=null;}
                recorder=null;movieWork=null;
                if(!quitting)
                {
                    UpdateTray();
                    if(exitAfterRecording){exitAfterRecording=false;Exit();}
                    else
                    {
                        if(restore && !capturing && shell!=null && !shell.Blocked)shell.Show();
                        if(failure!=null)
                        {
                            if(restore)UI.Error(shell.Win,failure);
                            else TrayNotice("录屏未完成。"+failure.Message,true);
                        }
                        else if(result!=null)
                        {
                            if(shell!=null && shell.Win.IsVisible && !shell.Blocked && (restore || shell.Win.IsActive))shell.RecordingSaved(result);
                            else TrayNotice((result.Warning??"录屏已保存")+"  "+RecordBar.Time(result.Elapsed)+"\n"+Path.GetFileName(result.Path)+" · 点击打开录屏文件夹",false);
                        }
                    }
                }
            }
        }
    }
    internal sealed partial class Shell
    {
        DispatcherTimer movieNotice;
        public void RecordingSaved(RecordingResult result)
        {
            var panel=Get<Border>("SavedMovie");
            if(movieNotice==null)
            {
                movieNotice=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
                movieNotice.Tick+=delegate{movieNotice.Stop();panel.Visibility=Visibility.Collapsed;};
            }
            movieNotice.Stop();
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            var heading=UI.Label("录屏已保存  "+RecordBar.Time(result.Elapsed),13,true,"Green");
            heading.Margin=new Thickness(3,0,12,0);heading.ToolTip=result.Path;line.Children.Add(heading);
            line.Children.Add(UI.ActionButton("播放","Play","Base",()=>Safe(()=>Sheet.OpenPath(result.Path))));
            line.Children.Add(UI.ActionButton("复制文件","Copy","Base",()=>Safe(()=>{
                if(!File.Exists(result.Path))throw new FileNotFoundException("录屏文件已移动。");
                Forms.Clipboard.SetDataObject(Pasteboard.MakeFiles(new[]{result.Path}),true,8,75);
                panel.Visibility=Visibility.Collapsed;Notify("已复制录屏文件，可粘贴发送");
            })));
            line.Children.Add(UI.ActionButton("打开目录","Folder","Base",()=>Safe(()=>Sheet.OpenPath(Path.GetDirectoryName(result.Path)))));
            var close=UI.ActionButton(null,"Close","Square",()=>panel.Visibility=Visibility.Collapsed);
            close.ToolTip="关闭";line.Children.Add(close);
            panel.Child=line;panel.Visibility=Visibility.Visible;movieNotice.Start();
            if(!String.IsNullOrEmpty(result.Warning))UI.Error(Win,new InvalidOperationException(result.Warning));
        }
    }
}
