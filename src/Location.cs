using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ShiPing
{
    // System folder dialog with address bar, drives and a "new folder" action.
    internal static class FolderChoice
    {
        [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")] class OpenDialog {}
        [ComImport,Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint n,IntPtr types);
            void SetFileTypeIndex(uint value);
            void GetFileTypeIndex(out uint value);
            void Advise(IntPtr sink,out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint flags);
            void GetOptions(out uint flags);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string text);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
            void GetResult(out IShellItem item);
        }
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr ctx,ref Guid handler,ref Guid iid,out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint mode,[MarshalAs(UnmanagedType.LPWStr)]out string path);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHCreateItemFromParsingName(string path,IntPtr ctx,ref Guid id,[MarshalAs(UnmanagedType.Interface)]out IShellItem item);
        public static string Pick(Window owner,string title,string start)
        {
            var dialog=(IDialog)new OpenDialog();
            IShellItem initial=null,result=null;
            try
            {
                uint flags;dialog.GetOptions(out flags);
                dialog.SetOptions(flags|0x20|0x40|0x800|0x2000000);
                dialog.SetTitle(title);dialog.SetOkButtonLabel("选择文件夹");
                var iid=typeof(IShellItem).GUID;
                if(Directory.Exists(start) && SHCreateItemFromParsingName(start,IntPtr.Zero,ref iid,out initial)>=0)
                    dialog.SetFolder(initial);
                int hr=dialog.Show(new WindowInteropHelper(owner).Handle);
                if(hr==unchecked((int)0x800704c7))return null;
                Marshal.ThrowExceptionForHR(hr);
                if(owner.Dispatcher.HasShutdownStarted || !owner.IsLoaded)return null;
                dialog.GetResult(out result);
                if(result==null)return null;
                string path;result.GetDisplayName(0x80058000,out path);return path;
            }
            finally
            {
                if(result!=null)Marshal.ReleaseComObject(result);
                if(initial!=null)Marshal.ReleaseComObject(initial);
                Marshal.ReleaseComObject(dialog);
            }
        }
    }

    internal static class StorageLocation
    {
        static readonly string[] managedFolders={"截图","录屏","History","Outbox","Trash"};
        static readonly Regex recording=new Regex(@"^拾屏_\d{8}_\d{6}_\d{3}( \(\d+\))?\.mp4$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        static bool Same(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        internal static string Normalize(string input)
        {
            string path=Environment.ExpandEnvironmentVariables((input??"").Trim().Trim('"'));
            if(!Regex.IsMatch(path,@"^[A-Za-z]:[\\/]"))throw new ArgumentException(@"请输入完整的本地路径，例如 D:\拾屏。");
            path=Path.GetFullPath(path);
            if(Same(path,Path.GetPathRoot(path)))path=Path.Combine(path,"拾屏");
            path=path.TrimEnd(Path.DirectorySeparatorChar);
            if(path.Length>145)throw new IOException("保存路径太长，请选择一个层级较浅的文件夹。");
            return path;
        }
        public static void Validate(HistoryStore store,string destination)
        {
            if(Same(store.Home,destination))return;
            foreach(var folder in managedFolders)
            {
                string before=Path.Combine(store.Home,folder)+"\\",after=Path.Combine(destination,folder)+"\\";
                if((destination+"\\").StartsWith(before,StringComparison.OrdinalIgnoreCase) ||
                   (store.Home+"\\").StartsWith(after,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请选择独立的保存位置，避免放在拾屏的内容子目录中。");
            }
            Directory.CreateDirectory(destination);
            foreach(var part in managedFolders)
            {
                string path=Path.Combine(destination,part);
                Directory.CreateDirectory(path);
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("所选目录中的 "+part+" 是文件夹链接，请选择一个独立文件夹。");
                if(part=="History" || part=="Trash")Directory.GetDirectories(path);
                string check=Path.Combine(path,".check-"+Guid.NewGuid().ToString("N"));
                using(File.Open(check,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                File.Delete(check);
            }
        }
        // Old copies are intentionally retained. Only known files belonging to this library
        // are transferred. Neither unrelated directory contents nor sharing caches are moved.
        static IEnumerable<string> Originals(HistoryStore before)
        {
            foreach(var shot in before.Entries())
            {
                if((File.GetAttributes(shot.Folder)&FileAttributes.ReparsePoint)!=0)continue;
                if(!shot.Broken && PictureOutput.Owned(shot,shot.Picture))yield return shot.Picture;
                foreach(string file in new[]{shot.Original,shot.Preview,Path.Combine(shot.Folder,"output.txt"),shot.Journal})
                    if(File.Exists(file) && (File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)yield return file;
            }
            foreach(var trashed in before.TrashEntries())
            {
                if((File.GetAttributes(trashed.Folder)&FileAttributes.ReparsePoint)!=0)continue;
                foreach(string file in new[]{trashed.Original,trashed.Preview,Path.Combine(trashed.Folder,"output.txt"),trashed.Journal,trashed.TrashedPicture,trashed.MetaFile})
                    if(File.Exists(file) && (File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)yield return file;
            }
            if(Directory.Exists(before.Movies))
                foreach(string file in Directory.EnumerateFiles(before.Movies,"*.mp4"))
                    if(recording.IsMatch(Path.GetFileName(file)) && (File.GetAttributes(file)&FileAttributes.ReparsePoint)==0)yield return file;
        }
        public static void CopyLibrary(HistoryStore before,string destination,CancellationToken stop,IProgress<int> progress)
        {
            if(Same(before.Home,destination))return;
            before.OutputFiles.Flush();
            if(!Directory.Exists(before.Home))throw new IOException("旧目录暂时不可用。请重新连接磁盘，或取消勾选复制后仅切换位置。");
            var plan=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            long bytes=0;
            foreach(var src in Originals(before))
            {
                stop.ThrowIfCancellationRequested();
                var target=Path.Combine(destination,src.Substring(before.Home.Length+1));
                if(File.Exists(target) || plan.ContainsKey(target))
                    throw new IOException("新位置已有同名记录。请另选空文件夹，或取消勾选复制，仅切换到已有资料。");
                plan.Add(target,src);bytes+=new FileInfo(src).Length;
            }
            if(bytes>0 && new DriveInfo(Path.GetPathRoot(destination)).AvailableFreeSpace<bytes+1048576)
                throw new IOException("目标盘空间不足。请更换位置或取消勾选复制。");
            var created=new List<string>();
            var buffer=new byte[1024*1024];
            long copied=0;int last=-1;
            try
            {
                foreach(var pair in plan)
                {
                    stop.ThrowIfCancellationRequested();
                    var target=pair.Key;var source=pair.Value;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using(var input=File.OpenRead(source))
                    using(var output=File.Open(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        created.Add(target);
                        int n;
                        while((n=input.Read(buffer,0,buffer.Length))>0)
                        {
                            stop.ThrowIfCancellationRequested();output.Write(buffer,0,n);copied+=n;
                            int pct=(int)(copied*100/Math.Max(1,bytes));
                            if(pct!=last && progress!=null){last=pct;progress.Report(pct);}
                        }
                        output.Flush(true);
                        if(input.Length!=output.Length)throw new IOException("复制文件不完整，请重试。");
                    }
                    File.SetLastWriteTimeUtc(target,File.GetLastWriteTimeUtc(source));
                }
                stop.ThrowIfCancellationRequested();
            }
            catch
            {
                // Only names created by this invocation can be rolled back.
                foreach(var file in created)try{File.Delete(file);}catch(Exception){}
                throw;
            }
        }
    }

    internal sealed class LocationDialog
    {
        readonly Sheet sheet;
        readonly Preferences settings;
        readonly HistoryStore store;
        readonly TextBox path=new TextBox{FontSize=14,VerticalContentAlignment=VerticalAlignment.Center};
        readonly CheckBox copy=new CheckBox{Content="复制已有截图、标注和录屏，保留旧文件",IsChecked=true};
        readonly TextBlock status=UI.Label("",13,false,"Quiet");
        readonly Button cancel;
        CancellationTokenSource stop;
        public Window Window{get{return sheet.Win;}}
        public LocationDialog(Window owner,Preferences prefs,HistoryStore history)
        {
            store=history;settings=prefs;
            sheet=new Sheet(owner,"更改保存位置","Folder",570,355);
            var content=new StackPanel();sheet.Body.Children.Add(content);
            var help=UI.Label("选择文件夹或输入路径。选择盘符根目录时会自动新建“拾屏”文件夹。",13,false,"Quiet");
            help.Margin=new Thickness(0,3,0,13);content.Children.Add(help);
            var area=new DockPanel{Height=38};
            var browse=UI.ActionButton("浏览…","Folder","Outline",Browse);
            browse.Margin=new Thickness(9,0,0,0);DockPanel.SetDock(browse,Dock.Right);
            path.Text=store.Home;System.Windows.Automation.AutomationProperties.SetName(path,"保存路径");
            area.Children.Add(browse);area.Children.Add(path);content.Children.Add(area);
            copy.Margin=new Thickness(0,18,0,8);content.Children.Add(copy);
            var note=UI.Label("取消勾选只切换位置。旧资料仍可通过切回原目录查看。分享缓存不复制。",12,false,"Quiet");
            content.Children.Add(note);
            status.Margin=new Thickness(0,11,0,0);content.Children.Add(status);
            var reset=UI.ActionButton("默认位置",null,"Base",()=>path.Text=Path.GetDirectoryName(prefs.Location));
            DockPanel.SetDock(reset,Dock.Left);sheet.Footer.Children.Add(reset);
            cancel=UI.ActionButton("取消复制",null,"Outline",()=>{if(stop!=null)stop.Cancel();});
            cancel.Visibility=Visibility.Collapsed;DockPanel.SetDock(cancel,Dock.Left);sheet.Footer.Children.Add(cancel);
            sheet.Add("取消",null,"Outline",()=>sheet.Win.Close());
            sheet.Add("使用此位置","Check","Primary",Apply);
            sheet.Win.IsVisibleChanged+=delegate{if(sheet.Win.IsVisible){path.Focus();path.SelectAll();}};
            sheet.Body.IsEnabledChanged+=delegate{reset.IsEnabled=sheet.Body.IsEnabled;};
        }
        void Browse()
        {
            try
            {
                var result=FolderChoice.Pick(sheet.Win,"选择拾屏保存位置",path.Text);
                if(result!=null)path.Text=StorageLocation.Normalize(result);
            }
            catch(Exception ex){UI.Error(sheet.Win,ex);}
        }
        public void Open(){sheet.Win.ShowDialog();}
        async void Apply()
        {
            if(sheet.Working)return;
            bool success=false;
            try
            {
                string dest=StorageLocation.Normalize(path.Text);
                if(String.Equals(dest,store.Home,StringComparison.OrdinalIgnoreCase)){sheet.Win.Close();return;}
                sheet.Lock(true);status.Text="正在检查目录…";status.SetResourceReference(TextBlock.ForegroundProperty,"Quiet");
                bool migrate=copy.IsChecked==true;
                stop=new CancellationTokenSource();
                cancel.Visibility=migrate?Visibility.Visible:Visibility.Collapsed;
                var progress=new Progress<int>(p=>{if(sheet.Working)status.Text="正在复制 · "+p+"%";});
                await Task.Run(()=>{
                    store.OutputFiles.Flush();
                    StorageLocation.Validate(store,dest);
                    if(migrate)StorageLocation.CopyLibrary(store,dest,stop.Token,progress);
                });
                var previous=settings.SaveFolder;
                settings.SaveFolder=dest;
                try{settings.Save();store.SwitchTo(dest);}
                catch{settings.SaveFolder=previous;throw;}
                success=true;
            }
            catch(OperationCanceledException){status.Text="已取消，当前保存位置未改变。";}
            catch(Exception ex){status.SetResourceReference(TextBlock.ForegroundProperty,"DangerInk");status.Text=ex.Message;status.ToolTip=ex.Message;}
            finally
            {
                sheet.Lock(false);cancel.Visibility=Visibility.Collapsed;
                if(stop!=null){stop.Dispose();stop=null;}
            }
            if(success)sheet.Win.Close();
        }
    }
}
