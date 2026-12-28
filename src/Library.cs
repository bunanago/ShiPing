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
            get { return Broken ? "记录不可用" : FormatDateLabel(When); }
        }
        internal static string FormatDateLabel(DateTime local)
        {
            if(local.Date==DateTime.Today) return "今天";
            if(local.Date==DateTime.Today.AddDays(-1)) return "昨天";
            return local.ToString(local.Year==DateTime.Now.Year?"MM/dd":"yy/MM/dd");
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

    internal sealed class TrashedShot : INotifyPropertyChanged
    {
        public string Id {get;private set;}
        public string Folder {get;private set;}
        public string Original { get {return Path.Combine(Folder,"image.png");} }
        public string Journal { get {return Path.Combine(Folder,"scene.xml");} }
        public string Preview { get {return Path.Combine(Folder,"thumb.png");} }
        public string TrashedPicture { get {return Path.Combine(Folder,HistoryStore.TrashPictureFile);} }
        public string MetaFile { get {return Path.Combine(Folder,HistoryStore.TrashMetaFile);} }
        public bool HasPicture {get;private set;}
        public string OriginalPictureName {get;private set;}
        public DateTime When {get;private set;}
        public DateTime DeletedUtc {get;private set;}
        public DateTime DeletedWhen {get {return DeletedUtc.ToLocalTime();}}
        public int Width {get;private set;}
        public int Height {get;private set;}
        public bool Edited {get;private set;}
        public bool Broken {get;private set;}
        string label;
        public string FileLabel {get {return label??(Broken?(OriginalPictureName??Id):PictureNames.Generated(When));}}
        public string Title {get {return Broken?(OriginalPictureName??"记录不可用"):(label??TimeLabel);}}
        public string TimeLabel {get {return Broken?"":When.ToString("HH:mm:ss");}}
        public string DateLabel {get {return Broken?"记录不可用":Shot.FormatDateLabel(When);}}
        public string CapturedLabel {get {return Broken?"记录不可用":DateLabel+" "+TimeLabel;}}
        public string DeletedTimeLabel {get {return DeletedWhen.ToString("HH:mm:ss");}}
        public string DeletedDateLabel {get {return Shot.FormatDateLabel(DeletedWhen);}}
        public string DeletedLabel {get {return DeletedDateLabel+" "+DeletedTimeLabel;}}
        public string Detail {get {return Broken?"":Width+" × "+Height;}}
        public string Description
        {
            get
            {
                if(Broken) return "记录不可用　删除于 "+DeletedLabel;
                return FileLabel+".png　拍摄于 "+CapturedLabel+"　删除于 "+DeletedLabel+"　"+Detail+(Edited?"　已编辑":"");
            }
        }
        WeakReference cached;
        public BitmapSource Thumb
        {
            get
            {
                var image=cached==null ? null : cached.Target as BitmapSource;
                if(image==null && !Broken)
                {
                    string source=File.Exists(Preview)?Preview:(File.Exists(Original)?Original:null);
                    if(source!=null)
                    {
                        try
                        {
                            using(var f=File.OpenRead(source))
                            {
                                var bmp=new BitmapImage();
                                bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;
                                if(source!=Preview && Width>300)bmp.DecodePixelWidth=300;
                                bmp.StreamSource=f;bmp.EndInit();bmp.Freeze();
                                image=bmp;cached=new WeakReference(image);
                            }
                        }
                        catch(Exception){return null;}
                    }
                }
                return image;
            }
        }
        public TrashedShot(string folder)
        {
            Folder=folder;
            Id=Path.GetFileName(folder);
        }
        public void Set(long utc,int w,int h,bool edited,string name,long deletedUtc,bool hasPicture,string originalPictureName)
        {
            PictureNames.Validate(name);
            label=name;
            When=new DateTime(utc,DateTimeKind.Utc).ToLocalTime();
            Width=w;Height=h;Edited=edited;Broken=false;
            DeletedUtc=new DateTime(deletedUtc,DateTimeKind.Utc);
            HasPicture=hasPicture;OriginalPictureName=originalPictureName;
            cached=null;
        }
        public void Fail(long deletedUtc,bool hasPicture,string originalPictureName)
        {
            Broken=true;
            DeletedUtc=new DateTime(deletedUtc,DateTimeKind.Utc);
            HasPicture=hasPicture;OriginalPictureName=originalPictureName;
            cached=null;
        }
        public event PropertyChangedEventHandler PropertyChanged { add {} remove {} }
    }

    internal sealed class HistoryStore
    {
        internal const string TrashPictureFile="picture.png";
        internal const string TrashMetaFile="trash.xml";
        string library;
        long lastDeletedTicks;
        internal readonly PictureOutput OutputFiles=new PictureOutput();
        internal Action<string> RemoveDirectory {get;set;}
        internal Action<string,string> MoveDirectory {get;set;}
        readonly XmlSerializer serializer=new XmlSerializer(typeof(Scene));
        internal static readonly Regex ValidId=new Regex(@"^\d{8}_\d{6}_\d{7}_[a-f0-9]{32}$",RegexOptions.CultureInvariant);
        public string Home {get{return Path.GetDirectoryName(library);}}
        public string Pictures {get{return Path.Combine(Home,"截图");}}
        public string Movies {get{return Path.Combine(Home,"录屏");}}
        public string Trash {get{return Path.Combine(Home,"Trash");}}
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
            Directory.CreateDirectory(library);Directory.CreateDirectory(Pictures);
            Directory.CreateDirectory(Movies);Directory.CreateDirectory(Trash);
        }
        public IEnumerable<Shot> Entries()
        {
            if(!Directory.Exists(library))yield break;
            var dirs=Directory.GetDirectories(library).OrderByDescending(s=>s,StringComparer.Ordinal);
            foreach(var dir in dirs)
            {
                if(!ValidId.IsMatch(Path.GetFileName(dir))) continue;
                yield return LoadShot(dir);
            }
        }
        Shot LoadShot(string dir)
        {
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
            return item;
        }
        void Check(Shot item)
        {
            var dir=Path.GetFullPath(item.Folder);
            if(!ValidId.IsMatch(item.Id) || !String.Equals(Path.GetDirectoryName(dir),library,StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("截图路径无效。");
        }
        string ResolveTrashPath(string id)
        {
            if(String.IsNullOrEmpty(id) || !ValidId.IsMatch(id))
                throw new InvalidDataException("截图标识无效。");
            string trashRoot=Path.GetFullPath(Trash);
            if(Directory.Exists(trashRoot) && (File.GetAttributes(trashRoot)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("历史删除目录无效。");
            string dir=Path.GetFullPath(Path.Combine(trashRoot,id));
            if(!String.Equals(Path.GetDirectoryName(dir),trashRoot,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("历史删除路径无效。");
            return dir;
        }
        void CheckTrashFolder(string folder,string id)
        {
            string trashRoot=Path.GetFullPath(Trash);
            string dir=Path.GetFullPath(folder);
            if(String.IsNullOrEmpty(id) || !ValidId.IsMatch(id) ||
                !String.Equals(Path.GetDirectoryName(dir),trashRoot,StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(trashRoot)&FileAttributes.ReparsePoint)!=0 ||
                (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("历史删除路径无效。");
        }
        void MoveFolder(string source,string destination)
        {
            if(MoveDirectory!=null)MoveDirectory(source,destination);
            else Directory.Move(source,destination);
        }
        DateTime ResolveDeletedUtc(DateTime? deletedUtc)
        {
            long ticks;
            if(deletedUtc.HasValue)
            {
                DateTime value=deletedUtc.Value;
                ticks=value.Kind==DateTimeKind.Local?value.ToUniversalTime().Ticks:value.Ticks;
            }
            else
            {
                ticks=DateTime.UtcNow.Ticks;
                if(ticks<=lastDeletedTicks)ticks=lastDeletedTicks+1;
            }
            if(ticks>lastDeletedTicks)lastDeletedTicks=ticks;
            return new DateTime(ticks,DateTimeKind.Utc);
        }
        static void WriteTrashMeta(string path,long deletedUtc,bool hasPicture,string pictureName)
        {
            Files.Atomic(path,s=>{
                using(var writer=XmlWriter.Create(s,new XmlWriterSettings{Indent=false,Encoding=new UTF8Encoding(false),CheckCharacters=true}))
                {
                    writer.WriteStartElement("Trashed");
                    writer.WriteAttributeString("Version","1");
                    writer.WriteAttributeString("DeletedUtc",XmlConvert.ToString(deletedUtc));
                    writer.WriteAttributeString("HasPicture",XmlConvert.ToString(hasPicture));
                    if(!String.IsNullOrEmpty(pictureName))
                        writer.WriteAttributeString("PictureName",pictureName);
                    writer.WriteEndElement();
                }
            });
        }
        static void ReadTrashMeta(string dir,out long deletedUtc,out bool hasPicture,out string pictureName)
        {
            string picPath=Path.Combine(dir,TrashPictureFile);
            bool picExists=File.Exists(picPath) && (File.GetAttributes(picPath)&FileAttributes.ReparsePoint)==0;
            string metaPath=Path.Combine(dir,TrashMetaFile);
            deletedUtc=Directory.GetLastWriteTimeUtc(dir).Ticks;
            hasPicture=picExists;
            pictureName=null;
            if(!File.Exists(metaPath) || (File.GetAttributes(metaPath)&FileAttributes.ReparsePoint)!=0)
                return;
            try
            {
                using(var reader=Files.Reader(metaPath))
                {
                    reader.MoveToContent();
                    if(reader.Name!="Trashed" || reader.GetAttribute("Version")!="1")
                        return;
                    long parsed=XmlConvert.ToInt64(reader.GetAttribute("DeletedUtc"));
                    if(parsed>0 && parsed<=DateTime.MaxValue.Ticks)
                        deletedUtc=parsed;
                    string hasPicAttr=reader.GetAttribute("HasPicture");
                    bool metaHasPic=!String.IsNullOrEmpty(hasPicAttr) && XmlConvert.ToBoolean(hasPicAttr);
                    hasPicture=picExists && metaHasPic;
                    string name=reader.GetAttribute("PictureName");
                    if(!String.IsNullOrEmpty(name))
                    {
                        try{PictureNames.Validate(name);pictureName=name;}
                        catch(Exception){pictureName=null;}
                    }
                }
            }
            catch(Exception){}
        }
        TrashedShot LoadTrashed(string dir)
        {
            long deletedUtc;bool hasPicture;string pictureName;
            ReadTrashMeta(dir,out deletedUtc,out hasPicture,out pictureName);
            var item=new TrashedShot(dir);
            try
            {
                CheckTrashFolder(dir,item.Id);
                using(var reader=Files.Reader(item.Journal))
                {
                    reader.MoveToContent();
                    if(reader.Name!="Screenshot" || reader.GetAttribute("Version")!="1" || !File.Exists(item.Original))
                        throw new InvalidDataException();
                    item.Set(XmlConvert.ToInt64(reader.GetAttribute("CreatedUtc")),
                        XmlConvert.ToInt32(reader.GetAttribute("DisplayW")),XmlConvert.ToInt32(reader.GetAttribute("DisplayH")),
                        XmlConvert.ToBoolean(reader.GetAttribute("HasEdits")),reader.GetAttribute("Label"),
                        deletedUtc,hasPicture,pictureName);
                }
                Pixels.CheckSize(item.Width,item.Height);
            }
            catch(Exception){item.Fail(deletedUtc,hasPicture,pictureName);}
            return item;
        }
        Scene TryLoadScene(string journalPath,string originalPath)
        {
            if(!File.Exists(journalPath) || !File.Exists(originalPath))return null;
            try
            {
                using(var reader=Files.Reader(journalPath))
                {
                    var state=(Scene)serializer.Deserialize(reader);
                    state.Validate();
                    if(state.Modified!=state.HasEdits || state.DisplayW!=state.Visible.Width || state.DisplayH!=state.Visible.Height)
                        return null;
                    return state;
                }
            }
            catch(Exception){return null;}
        }
        static void ClearFileReadOnly(string path)
        {
            if(!File.Exists(path))return;
            var attrs=File.GetAttributes(path);
            if((attrs&FileAttributes.ReparsePoint)==0 && (attrs&(FileAttributes.ReadOnly|FileAttributes.Hidden|FileAttributes.System))!=0)
                File.SetAttributes(path,FileAttributes.Normal);
        }
        static void ClearReadOnlyRecursive(string dir)
        {
            if(!Directory.Exists(dir))return;
            var dirAttrs=File.GetAttributes(dir);
            if((dirAttrs&FileAttributes.ReparsePoint)!=0)
                throw new IOException("目录包含无效链接，已停止彻底删除。");
            foreach(var file in Directory.GetFiles(dir))
            {
                try{ClearFileReadOnly(file);}
                catch(FileNotFoundException){}
            }
            foreach(var sub in Directory.GetDirectories(dir))
                ClearReadOnlyRecursive(sub);
            if((dirAttrs&FileAttributes.ReadOnly)!=0)
                File.SetAttributes(dir,dirAttrs&~FileAttributes.ReadOnly);
        }
        static void DeleteDirectoryPermanently(string dir)
        {
            if(!Directory.Exists(dir))return;
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("目录包含无效链接，已停止彻底删除。");
            ClearReadOnlyRecursive(dir);
            try{Directory.Delete(dir,true);}
            catch(DirectoryNotFoundException){}
        }
        public List<TrashedShot> TrashEntries()
        {
            var list=new List<TrashedShot>();
            if(!Directory.Exists(Trash) || (File.GetAttributes(Trash)&FileAttributes.ReparsePoint)!=0)
                return list;
            foreach(var dir in Directory.GetDirectories(Trash))
            {
                if(!ValidId.IsMatch(Path.GetFileName(dir)))continue;
                if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                list.Add(LoadTrashed(dir));
            }
            return list.OrderByDescending(x=>x.DeletedUtc.Ticks).ThenByDescending(x=>x.Id,StringComparer.Ordinal).ToList();
        }
        public int TrashCount()
        {
            if(!Directory.Exists(Trash) || (File.GetAttributes(Trash)&FileAttributes.ReparsePoint)!=0)
                return 0;
            int total=0;
            foreach(var dir in Directory.GetDirectories(Trash))
            {
                if(ValidId.IsMatch(Path.GetFileName(dir)) && (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)
                    total++;
            }
            return total;
        }
        public TrashedShot MoveToTrash(Shot shot,DateTime? deletedUtc=null)
        {
            if(shot==null)throw new ArgumentNullException("shot");
            Check(shot);OutputFiles.Flush();
            Directory.CreateDirectory(Trash);
            if((File.GetAttributes(Trash)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("历史删除目录无效。");
            string destination=Path.Combine(Trash,shot.Id);
            if(Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("历史删除中已存在同名记录。");
            DateTime stamp=ResolveDeletedUtc(deletedUtc);
            bool owned=!shot.Broken && PictureOutput.Owned(shot,shot.Picture);
            string originalPictureName=shot.Broken?null:shot.FileLabel;
            string stagedPicture=Path.Combine(shot.Folder,TrashPictureFile);
            string stagedMeta=Path.Combine(shot.Folder,TrashMetaFile);
            bool movedPicture=false,wroteMeta=false;
            try
            {
                if(owned)
                {
                    File.Move(shot.Picture,stagedPicture);
                    movedPicture=true;
                }
                WriteTrashMeta(stagedMeta,stamp.Ticks,movedPicture,originalPictureName);
                wroteMeta=true;
                MoveFolder(shot.Folder,destination);
            }
            catch
            {
                if(wroteMeta)try{ClearFileReadOnly(stagedMeta);File.Delete(stagedMeta);}catch(Exception){}
                if(movedPicture && File.Exists(stagedPicture))
                    try{if(!File.Exists(shot.Picture))File.Move(stagedPicture,shot.Picture);}catch(Exception){}
                throw;
            }
            return LoadTrashed(destination);
        }
        public Shot RestoreFromTrash(string id)
        {
            string trashDir=ResolveTrashPath(id);
            if(!Directory.Exists(trashDir))
                throw new DirectoryNotFoundException("这条删除记录已不存在。");
            CheckTrashFolder(trashDir,id);
            OutputFiles.Flush();
            Ensure();
            if((File.GetAttributes(library)&FileAttributes.ReparsePoint)!=0 ||
                (File.GetAttributes(Pictures)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("保存目录无效。");
            string activeDir=Path.Combine(library,id);
            if(Directory.Exists(activeDir) || File.Exists(activeDir))
                throw new IOException("历史记录中已存在相同标识的截图。");
            long deletedUtc;bool hasPicture;string originalPictureName;
            ReadTrashMeta(trashDir,out deletedUtc,out hasPicture,out originalPictureName);
            Scene scene=TryLoadScene(Path.Combine(trashDir,"scene.xml"),Path.Combine(trashDir,"image.png"));
            string trashPic=Path.Combine(trashDir,TrashPictureFile);
            bool restorePicture=hasPicture && File.Exists(trashPic) && (File.GetAttributes(trashPic)&FileAttributes.ReparsePoint)==0;
            byte[] oldJournal=null,oldOutput=null;
            string targetPic=null;
            bool movedFolder=false,movedPicture=false,rewroteJournal=false,markedOutput=false;
            try
            {
                MoveFolder(trashDir,activeDir);
                movedFolder=true;
                var restored=new Shot(activeDir);
                string activePic=Path.Combine(activeDir,TrashPictureFile);
                string activeMeta=Path.Combine(activeDir,TrashMetaFile);
                string activeOutput=Path.Combine(activeDir,"output.txt");
                if(restorePicture && File.Exists(activePic))
                {
                    string generated=scene!=null
                        ? PictureNames.Generated(new DateTime(scene.CreatedUtc,DateTimeKind.Utc).ToLocalTime())
                        : null;
                    string wanted=scene!=null
                        ? (scene.Label??originalPictureName??generated)
                        : originalPictureName;
                    if(!String.IsNullOrEmpty(wanted))
                    {
                        string resolved=PictureNames.Unique(Pictures,wanted,null);
                        targetPic=Path.Combine(Pictures,resolved+".png");
                        File.Move(activePic,targetPic);
                        movedPicture=true;
                        if(scene!=null)
                        {
                            string newLabel=resolved==generated?null:resolved;
                            if(!String.Equals(scene.Label,newLabel,StringComparison.Ordinal))
                            {
                                oldJournal=File.ReadAllBytes(restored.Journal);
                                ClearFileReadOnly(restored.Journal);
                                scene.Label=newLabel;
                                Files.Serialize(restored.Journal,scene,serializer);
                                rewroteJournal=true;
                            }
                        }
                        if(File.Exists(activeOutput))
                        {
                            oldOutput=File.ReadAllBytes(activeOutput);
                            ClearFileReadOnly(activeOutput);
                        }
                        PictureOutput.Mark(restored,targetPic);
                        markedOutput=true;
                    }
                }
                if(File.Exists(activeMeta))
                {
                    ClearFileReadOnly(activeMeta);
                    File.Delete(activeMeta);
                }
            }
            catch
            {
                if(movedFolder)
                {
                    string activePic=Path.Combine(activeDir,TrashPictureFile);
                    string activeJournal=Path.Combine(activeDir,"scene.xml");
                    string activeOutput=Path.Combine(activeDir,"output.txt");
                    if(rewroteJournal && oldJournal!=null)
                        try{ClearFileReadOnly(activeJournal);File.WriteAllBytes(activeJournal,oldJournal);}catch(Exception){}
                    if(markedOutput && oldOutput!=null)
                        try{ClearFileReadOnly(activeOutput);File.WriteAllBytes(activeOutput,oldOutput);}catch(Exception){}
                    if(movedPicture && targetPic!=null && File.Exists(targetPic) && !File.Exists(activePic))
                        try{File.Move(targetPic,activePic);}catch(Exception){}
                    try{MoveFolder(activeDir,trashDir);}catch(Exception){}
                }
                throw;
            }
            return LoadShot(activeDir);
        }
        public bool PermanentDeleteFromTrash(string id)
        {
            string dir=ResolveTrashPath(id);
            if(!Directory.Exists(dir))return false;
            DeleteDirectoryPermanently(dir);
            return true;
        }
        public int ClearTrash()
        {
            if(!Directory.Exists(Trash))return 0;
            if((File.GetAttributes(Trash)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("历史删除目录无效。");
            int removed=0;
            Exception failure=null;
            foreach(var dir in Directory.GetDirectories(Trash))
            {
                if(!ValidId.IsMatch(Path.GetFileName(dir)))continue;
                try
                {
                    DeleteDirectoryPermanently(dir);
                    removed++;
                }
                catch(Exception ex)
                {
                    if(failure==null)failure=ex;
                }
            }
            if(failure!=null)throw failure;
            return removed;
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
