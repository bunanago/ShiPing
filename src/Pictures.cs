using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ShiPing
{
    internal static class PictureNames
    {
        public static string Generated(DateTime date)
        {
            return "拾屏_"+date.ToString("yyyyMMdd_HHmmss_fff",CultureInfo.InvariantCulture);
        }
        internal const int Limit=72;
        static readonly Regex reserved=new Regex(@"^(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³]|conin\$|conout\$)\s*(\.|$)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        public static string Normalize(string text)
        {
            string value=(text??"").Trim();
            while(value.EndsWith(".png",StringComparison.OrdinalIgnoreCase))value=value.Substring(0,value.Length-4).Trim();
            if(value.Length==0)return null;
            if(value.Length>Limit || value.EndsWith(".",StringComparison.Ordinal) ||
               value.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || reserved.IsMatch(value) ||
               value.Any(c=>Char.GetUnicodeCategory(c)==UnicodeCategory.Format && c!='\u200D'))
                throw new ArgumentException("请使用不超过 72 个字符的文件名，避开系统保留名和 \\ / : * ? \" < > |。");
            System.Xml.XmlConvert.VerifyXmlChars(value);
            return value;
        }
        public static void Validate(string name)
        {
            if(name!=null && !String.Equals(Normalize(name),name,StringComparison.Ordinal))
                throw new InvalidDataException("截图文件名无效。");
        }
        public static string Unique(string directory,string requested,string previous)
        {
            Validate(requested);
            if(String.IsNullOrEmpty(requested))throw new ArgumentException("文件名不能为空。");
            string name=requested;
            for(int i=2;;i++)
            {
                var full=Path.Combine(directory,name+".png");
                if(String.Equals(full,previous,StringComparison.OrdinalIgnoreCase) || (!File.Exists(full) && !Directory.Exists(full)))return name;
                string suffix=" ("+i.ToString(CultureInfo.InvariantCulture)+")";
                int take=Math.Min(Limit-suffix.Length,requested.Length);
                if(Char.IsHighSurrogate(requested[take-1]))take--;
                name=requested.Substring(0,take).TrimEnd()+suffix;
            }
        }
    }

    // Human-readable PNGs are separate from image.png and the undo journal.
    // Only replace files whose recorded name, last-write time and size still match.
    internal sealed class PictureOutput
    {
        readonly object gate=new object();
        readonly Dictionary<Shot,Bitmap> waiting=new Dictionary<Shot,Bitmap>();
        Task worker;
        internal bool Background;
        public Action<string> Failed;
        static string Info(Shot item){return Path.Combine(item.Folder,"output.txt");}
        static string Stamp(string path)
        {
            var file=new FileInfo(path);
            return file.Name+"\n"+file.Length.ToString(CultureInfo.InvariantCulture)+"\n"+
                file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        }
        public static bool Owned(Shot item,string path)
        {
            return File.Exists(path) && File.Exists(Info(item)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0 &&
                String.Equals(File.ReadAllText(Info(item)),Stamp(path),StringComparison.Ordinal);
        }
        public static void Mark(Shot item,string path)
        {
            var bytes=Encoding.UTF8.GetBytes(Stamp(path));
            Files.Atomic(Info(item),s=>s.Write(bytes,0,bytes.Length));
        }
        static void Update(Shot item,Bitmap picture)
        {
            if(File.Exists(item.Picture) && !Owned(item,item.Picture))
                throw new IOException("同名 PNG 已在外部改动，已保留外部文件。请给截图改名以生成新的 PNG。");
            Files.Png(item.Picture,picture);Mark(item,item.Picture);
        }
        public void Save(Shot item,Bitmap picture)
        {
            if(!Background){Update(item,picture);return;}
            // Coalesce repeated strokes while the PNG encoder is working.
            Bitmap snapshot=picture.Clone(new Rectangle(Point.Empty,picture.Size),Pixels.Format);
            lock(gate)
            {
                Bitmap older;
                if(waiting.TryGetValue(item,out older))older.Dispose();
                waiting[item]=snapshot;
                if(worker==null)worker=Task.Run((Action)Drain);
            }
        }
        void Drain()
        {
            for(;;)
            {
                KeyValuePair<Shot,Bitmap> job;
                lock(gate)
                {
                    if(waiting.Count==0){worker=null;return;}
                    job=waiting.First();waiting.Remove(job.Key);
                }
                using(var frame=job.Value)
                {
                    try{Update(job.Key,frame);}
                    catch(Exception ex)
                    {
                        try{if(Failed!=null)Failed("编辑记录已保存，PNG 未更新。"+ex.Message);}
                        catch(Exception){}
                    }
                }
            }
        }
        public void Flush()
        {
            Task pending;
            lock(gate)pending=worker;
            if(pending!=null)pending.GetAwaiter().GetResult();
        }
    }
}
