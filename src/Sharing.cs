using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal sealed class Choice
    {
        public readonly Shot Shot;
        public readonly bool Original;
        public Choice(Shot shot,bool original){ Shot=shot; Original=original; }
        public string Version { get {return Original || !Shot.Edited ? "原图" : "编辑版";} }
    }

    internal sealed class Outbox
    {
        readonly HistoryStore history;
        string root{get{return Path.Combine(history.Home,"Outbox");}}
        public Outbox(string home, HistoryStore history)
        {
            this.history=history;
        }
        // Delete only our own expired batch files. Leave unrelated files and directories untouched.
        public void Purge(bool includeRecent)
        {
            if(!Directory.Exists(root)) return;
            foreach(var dir in Directory.GetDirectories(root))
            {
                Guid id;
                if(!Guid.TryParseExact(Path.GetFileName(dir),"N",out id)) continue;
                try
                {
                    if((File.GetAttributes(dir)&System.IO.FileAttributes.ReparsePoint)!=0) continue;
                    if(!includeRecent && Directory.GetLastWriteTimeUtc(dir)>DateTime.UtcNow.AddHours(-24)) continue;
                    foreach(string file in Directory.GetFiles(dir))
                        if(Regex.IsMatch(Path.GetFileName(file),@"^\d{2,}_.{1,72}_(原图|编辑版)\.png$")) File.Delete(file);
                    if(!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir,false);
                }
                catch(IOException){if(includeRecent) throw;}
                catch(UnauthorizedAccessException){if(includeRecent) throw;}
            }
        }
        public string[] Prepare(IList<Choice> choices)
        {
            if(choices.Count==0) throw new InvalidOperationException("请先勾选图片。");
            var folder=Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var paths=new List<string>();
            try
            {
                for(int i=0;i<choices.Count;i++)
                {
                    var c=choices[i];
                    string path=Path.Combine(folder,(i+1).ToString("D2")+"_"+c.Shot.FileLabel+"_"+c.Version+".png");
                    using(var image=history.Render(c.Shot,c.Original)) Files.Png(path,image);
                    paths.Add(path);
                }
                return paths.ToArray();
            }
            catch
            {
                foreach(var p in paths) try{File.Delete(p);}catch(Exception){}
                try{Directory.Delete(folder,false);}catch(Exception){}
                throw;
            }
        }
        public static string[] Export(string[] paths,string destination)
        {
            var copies=new List<string>();
            foreach(var src in paths)
            {
                string name=Path.GetFileNameWithoutExtension(src);
                string target=Path.Combine(destination,name+".png");
                int index=2;
                while(File.Exists(target)) target=Path.Combine(destination,name+" ("+(index++)+").png");
                File.Copy(src,target,false);
                copies.Add(target);
            }
            return copies.ToArray();
        }
        public static Bitmap Join(string[] paths)
        {
            if(paths.Length==0) throw new ArgumentException("没有可拼接的图片。");
            int w=0,h=0;
            foreach(var file in paths)
            {
                using(var b=Image.FromFile(file))
                {
                    w=Math.Max(w,b.Width);h=checked(h+b.Height);
                    Pixels.CheckSize(w,h);
                }
            }
            var joined=new Bitmap(w,h,Pixels.Format);
            try
            {
                using(var g=Graphics.FromImage(joined))
                {
                    g.Clear(Color.White);
                    int y=0;
                    foreach(var file in paths)
                        using(var b=Image.FromFile(file))
                        {
                            g.DrawImageUnscaled(b,(w-b.Width)/2,y);y+=b.Height;
                        }
                }
                return joined;
            }
            catch{joined.Dispose();throw;}
        }
    }

    internal static class Pasteboard
    {
        public static Forms.DataObject MakeFiles(string[] paths)
        {
            var dto=new Forms.DataObject();
            var names=new StringCollection();
            names.AddRange(paths);
            dto.SetFileDropList(names);
            dto.SetData("Preferred DropEffect",new MemoryStream(new byte[]{1,0,0,0}));
            return dto;
        }
        public static void CopyFiles(string[] paths)
        {
            if(paths.Length==1)
            {
                using(var b=Pixels.Load(paths[0])) CopyImage(b);
                return;
            }
            Forms.Clipboard.SetDataObject(MakeFiles(paths),true,8,75);
        }
        public static void CopyImage(Bitmap image)
        {
            var data=new Forms.DataObject();
            using(var stream=new MemoryStream())
            {
                image.Save(stream,ImageFormat.Png);stream.Position=0;
                data.SetData("PNG",false,stream);
                data.SetImage(image);
                Forms.Clipboard.SetDataObject(data,true,8,75);
            }
        }
        public static void CopyText(string text)
        {
            var data=new Forms.DataObject();
            data.SetText(text,Forms.TextDataFormat.UnicodeText);
            Forms.Clipboard.SetDataObject(data,true,8,75);
        }
    }

    [ComImport,Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShareWindow
    {
        IntPtr GetForWindow(IntPtr window,[In] ref Guid iid);
        void ShowShareUIForWindow(IntPtr window);
    }

    internal sealed class WindowsShare : IDisposable
    {
        readonly IShareWindow factory;
        readonly IntPtr window;
        readonly DataTransferManager manager;
        IStorageItem[] items;
        public WindowsShare(IntPtr handle)
        {
            window=handle;
            factory=(IShareWindow)WindowsRuntimeMarshal.GetActivationFactory(typeof(DataTransferManager));
            Guid iid=new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
            IntPtr pointer=factory.GetForWindow(window,ref iid);
            try {manager=(DataTransferManager)Marshal.GetObjectForIUnknown(pointer);}
            finally {Marshal.Release(pointer);}
            manager.DataRequested+=OnRequest;
        }
        public static async Task<IStorageItem[]> Resolve(string[] files)
        {
            var result=new List<IStorageItem>();
            foreach(string file in files)
                result.Add(await WindowsTask.Await(StorageFile.GetFileFromPathAsync(Path.GetFullPath(file))).ConfigureAwait(false));
            return result.ToArray();
        }
        public async Task ShowAsync(string[] files)
        {
            items=await Resolve(files);
            factory.ShowShareUIForWindow(window);
        }
        void OnRequest(DataTransferManager sender,DataRequestedEventArgs args)
        {
            try
            {
                if(items==null || items.Length==0){args.Request.FailWithDisplayText("请先勾选截图。");return;}
                args.Request.Data.Properties.Title="拾屏 · "+items.Length+" 张截图";
                args.Request.Data.SetStorageItems(items,true);
            }
            catch(Exception){args.Request.FailWithDisplayText("无法加载截图，请改用复制或导出。");}
        }
        public void Dispose(){manager.DataRequested-=OnRequest;items=null;}
    }
}
