using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Serialization;
using VbFiles = Microsoft.VisualBasic.FileIO;

namespace ShiPing
{
    internal static class Files
    {
        public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShiPing");
        public static void Atomic(string file,Action<Stream> content)
        {
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    content(stream);
                    stream.Flush(true);
                }
                if(File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
            }
            finally { if(File.Exists(temp)) try{File.Delete(temp);} catch(IOException){} }
        }
        public static void Png(string file,Bitmap image)
        {
            Atomic(file,s=>image.Save(s,ImageFormat.Png));
        }
        public static XmlReader Reader(string path)
        {
            return XmlReader.Create(path,new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, IgnoreWhitespace=true,
                MaxCharactersInDocument=64*1024*1024, CloseInput=true
            });
        }
        public static void Serialize<T>(string path,T value,XmlSerializer xml)
        {
            Atomic(path,s=>{
                using(var writer=XmlWriter.Create(s,new XmlWriterSettings{Indent=false,Encoding=new UTF8Encoding(false),CheckCharacters=true}))
                    xml.Serialize(writer,value);
            });
        }
    }

    internal sealed class Shot : INotifyPropertyChanged
    {
        public string Id {get;private set;}
        public string Folder {get;private set;}
        public string Original { get {return Path.Combine(Folder,"image.png");} }
        public string Journal { get {return Path.Combine(Folder,"scene.xml");} }
        public string Preview { get {return Path.Combine(Folder,"thumb.png");} }
        public DateTime When {get;private set;}
        public int Width {get;private set;}
        public int Height {get;private set;}
        public bool Edited {get;private set;}
        public bool Broken {get;private set;}
        public string TimeLabel {get {return When.ToString("HH:mm:ss");}}
        public string DateLabel
        {
            get
            {
                if(Broken) return "记录不可用";
                if(When.Date==DateTime.Today) return "今天";
                if(When.Date==DateTime.Today.AddDays(-1)) return "昨天";
                return When.ToString(When.Year==DateTime.Now.Year?"MM/dd":"yy/MM/dd");
            }
        }
        public string Detail {get {return Width+" × "+Height;}}
        public string Description {get {return FileLabel+".png　"+DateLabel+" "+TimeLabel+"　"+Detail+(Edited?"　已编辑":"");}}
        string label;
        public string FileLabel {get {return label??PictureNames.Generated(When);}}
        public string Title {get {return label??TimeLabel;}}
        public string Picture {get {return Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Folder)),"截图",FileLabel+".png");}}
        bool chosen;
        public bool Chosen
        {
            get {return chosen;}
            set {if(chosen==value || (value && Broken)) return; chosen=value;Notify("Chosen");}
        }
        WeakReference cached;
        public BitmapSource Thumb
        {
            get
            {
                var image=cached==null ? null : cached.Target as BitmapSource;
                if(image==null && !Broken)
                {
                    try
                    {
                        using(var f=File.OpenRead(Preview))
                        {
                            var bmp=new BitmapImage();
                            bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;
                            bmp.StreamSource=f;bmp.EndInit();bmp.Freeze();
                            image=bmp;cached=new WeakReference(image);
                        }
                    }
                    catch(Exception){return null;}
                }
                return image;
            }
        }
        public Shot(string folder)
        {
            Folder=folder;
            Id=Path.GetFileName(folder);
        }
        public void Set(long utc,int w,int h,bool edited,string name=null)
        {
            PictureNames.Validate(name);
            label=name;
            When=new DateTime(utc,DateTimeKind.Utc).ToLocalTime();
            Width=w; Height=h;Edited=edited;Broken=false; cached=null;Notify("");
        }
        public void SetLabel(string name){PictureNames.Validate(name);label=name;Notify("");}
        public void Fail()
        {
            Broken=true;Chosen=false;cached=null;Notify("");
        }
        public event PropertyChangedEventHandler PropertyChanged;
        void Notify(string property)
        {
            var listener=PropertyChanged;
            if(listener!=null) listener(this,new PropertyChangedEventArgs(property));
        }
    }

    internal sealed class HistoryStore
    {
        string library;
        internal readonly PictureOutput OutputFiles=new PictureOutput();
        internal Action<string> RemoveDirectory {get;set;}
        readonly XmlSerializer serializer=new XmlSerializer(typeof(Scene));
        internal static readonly Regex ValidId=new Regex(@"^\d{8}_\d{6}_\d{7}_[a-f0-9]{32}$",RegexOptions.CultureInvariant);
        public string Home {get{return Path.GetDirectoryName(library);}}
        public string Pictures {get{return Path.Combine(Home,"截图");}}
        public string Movies {get{return Path.Combine(Home,"录屏");}}
        public string Root {get {return library;}}
        public HistoryStore(string home,bool tolerateMissing=false)
        {
            SwitchTo(home);
            if(!tolerateMissing)Ensure();
        }
        public void SwitchTo(string home)
        {
            OutputFiles.Flush();
            library=Path.GetFullPath(Path.Combine(home,"History"));
        }
        public void Ensure()
        {
            Directory.CreateDirectory(library);Directory.CreateDirectory(Pictures);Directory.CreateDirectory(Movies);
        }
        public IEnumerable<Shot> Entries()
        {
            if(!Directory.Exists(library))yield break;
            var dirs=Directory.GetDirectories(library).OrderByDescending(s=>s,StringComparer.Ordinal);
            foreach(var dir in dirs)
            {
                if(!ValidId.IsMatch(Path.GetFileName(dir))) continue;
                var item=new Shot(dir);
                try
                {
                    Check(item);
                    using(var reader=Files.Reader(item.Journal))
                    {
                        reader.MoveToContent();
                        if(reader.Name!="Screenshot" || reader.GetAttribute("Version")!="1" || !File.Exists(item.Original))
                            throw new InvalidDataException();
                        item.Set(XmlConvert.ToInt64(reader.GetAttribute("CreatedUtc")),
                            XmlConvert.ToInt32(reader.GetAttribute("DisplayW")),XmlConvert.ToInt32(reader.GetAttribute("DisplayH")),
                              XmlConvert.ToBoolean(reader.GetAttribute("HasEdits")),reader.GetAttribute("Label"));
                    }
                    Pixels.CheckSize(item.Width,item.Height);
                }
                catch(Exception){item.Fail();}
                yield return item;
            }
        }
        void Check(Shot item)
        {
            var dir=Path.GetFullPath(item.Folder);
            if(!ValidId.IsMatch(item.Id) || !String.Equals(Path.GetDirectoryName(dir),library,StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("截图路径无效。");
        }
        public Scene Load(Shot item)
        {
            Check(item);
            if(!File.Exists(item.Journal)) throw new InvalidDataException("找不到编辑记录，已停止打开这张图。");
            using(var reader=Files.Reader(item.Journal))
            {
                var state=(Scene)serializer.Deserialize(reader);
                state.Validate();
                if(state.Modified!=state.HasEdits || state.DisplayW!=state.Visible.Width || state.DisplayH!=state.Visible.Height)
                    throw new InvalidDataException("编辑记录校验失败。");
                return state;
            }
        }
        public Bitmap Render(Shot item,bool useOriginal)
        {
            var scene=Load(item);
            using(var b=Pixels.Load(item.Original))
                return useOriginal ? Pixels.Copy(b) : Painter.Flatten(b,scene);
        }
        public Shot Create(Bitmap image,DateTime? captured=null)
        {
            Ensure();
            Pixels.CheckSize(image.Width,image.Height);
            DateTime now=captured??DateTime.UtcNow;
            string id=now.ToString("yyyyMMdd_HHmmss_fffffff",CultureInfo.InvariantCulture)+"_"+Guid.NewGuid().ToString("N");
            var staging=new Shot(Path.Combine(library,"writing-"+id));
            var item=new Shot(Path.Combine(library,id));
            var scene=new Scene{CreatedUtc=now.Ticks, Width=image.Width,Height=image.Height};
            string normal=PictureNames.Generated(now.ToLocalTime());
            var unique=PictureNames.Unique(Pictures,normal,null);
            scene.Label=unique==normal?null:unique;
            item.Set(scene.CreatedUtc,scene.Width,scene.Height,false,scene.Label);
            Directory.CreateDirectory(staging.Folder);
            bool madePicture=false;
            try
            {
                Files.Png(staging.Original,image);
                Write(staging,scene,image);
                File.Copy(staging.Original,item.Picture,false);madePicture=true;
                PictureOutput.Mark(staging,item.Picture);
                Directory.Move(staging.Folder,item.Folder);
            }
            catch
            {
                if(madePicture)try{File.Delete(item.Picture);}catch(Exception){}
                foreach(var file in new[]{staging.Original,staging.Preview,staging.Journal,Path.Combine(staging.Folder,"output.txt")})
                    try{File.Delete(file);}catch(Exception){}
                try{Directory.Delete(staging.Folder,false);}catch(Exception){}
                throw;
            }
            return item;
        }
        public void Save(Shot item,Scene scene,Bitmap preview)
        {
            Check(item); Write(item,scene,preview);
            item.Set(scene.CreatedUtc,preview.Width,preview.Height,scene.Modified,scene.Label);
            OutputFiles.Save(item,preview);
        }
        public void Rename(Shot item,Scene state,string input,Bitmap preview)
        {
            Check(item);OutputFiles.Flush();
            var generated=PictureNames.Generated(item.When);
            var wanted=PictureNames.Normalize(input)??generated;
            var previous=item.Picture;
            bool owns=PictureOutput.Owned(item,previous);
            string next=PictureNames.Unique(Pictures,wanted,owns?previous:null);
            var target=Path.Combine(Pictures,next+".png");
            string oldLabel=state.Label;
            if(owns && next==item.FileLabel)return;
            var renamed=next==generated?null:next;
            bool moved=false,created=false;
            try
            {
                if(owns){File.Move(previous,target);moved=true;}
                else{Files.Png(target,preview);created=true;}
                state.Label=renamed;
                PictureOutput.Mark(item,target);
                Files.Serialize(item.Journal,state,serializer);
                item.SetLabel(renamed);
            }
            catch
            {
                state.Label=oldLabel;
                if(moved)try{File.Move(target,previous);PictureOutput.Mark(item,previous);}catch(Exception){}
                if(created)try{File.Delete(target);}catch(Exception){}
                throw;
            }
        }
        void Write(Shot item,Scene state,Bitmap preview)
        {
            state.Validate();
            if(preview.Width!=state.Visible.Width || preview.Height!=state.Visible.Height)
                throw new InvalidOperationException("预览图和裁剪范围不一致。");
            state.DisplayW=preview.Width;state.DisplayH=preview.Height;state.HasEdits=state.Modified;
            // A failed edit must never be mistaken for a successfully saved original.
            Files.Serialize(item.Journal,state,serializer);
            try
            {
                using(var thumb=Pixels.Thumb(preview,300,196)) Files.Png(item.Preview,thumb);
            }
            catch(Exception)
            {
                // A thumbnail is a cache. Sharing always renders from the validated journal.
                try{File.Delete(item.Preview);}catch(Exception){}
            }
        }
        public void Recycle(Shot shot)
        {
            Check(shot);OutputFiles.Flush();
            var backup=Path.Combine(shot.Folder,shot.FileLabel+".png");
            if(File.Exists(backup))backup=Path.Combine(shot.Folder,"saved-"+Guid.NewGuid().ToString("N")+".png");
            bool owned=PictureOutput.Owned(shot,shot.Picture);
            if(owned)File.Move(shot.Picture,backup);
            try
            {
                if(RemoveDirectory!=null)RemoveDirectory(shot.Folder);
                else VbFiles.FileSystem.DeleteDirectory(shot.Folder,VbFiles.UIOption.OnlyErrorDialogs,
                    VbFiles.RecycleOption.SendToRecycleBin,VbFiles.UICancelOption.ThrowException);
            }
            catch
            {
                if(owned && File.Exists(backup))File.Move(backup,shot.Picture);
                throw;
            }
        }
    }
}
