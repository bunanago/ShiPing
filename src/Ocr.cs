using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ShiPing
{
    // The OS' split .winmd files work without installing an SDK. Project async operations explicitly.
    internal static class WindowsTask
    {
        public static Task<T> Await<T>(IAsyncOperation<T> operation)
        {
            var ready=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed=(finished,status)=>{
                try
                {
                    if(status==AsyncStatus.Canceled) ready.TrySetCanceled();
                    else ready.TrySetResult(finished.GetResults());
                }
                catch(Exception ex){ready.TrySetException(ex);}
                finally { try{finished.Close();}catch(Exception){} }
            };
            return ready.Task;
        }
    }

    internal sealed class ReadLanguage
    {
        public string Tag;
        public string Name;
        public override string ToString(){return Name;}
    }

    internal static class LocalOcr
    {
        public static List<ReadLanguage> Installed()
        {
            return OcrEngine.AvailableRecognizerLanguages
                .OrderBy(l=>l.LanguageTag.StartsWith("zh-Hans")?0:l.LanguageTag.StartsWith("zh")?1:2)
                .Select(l=>new ReadLanguage{Tag=l.LanguageTag,Name=l.NativeName}).ToList();
        }
        static Bitmap Prepare(Bitmap input)
        {
            int limit=(int)OcrEngine.MaxImageDimension;
            const int edge=18;
            int side=Math.Max(input.Width,input.Height);
            double scale=side<480 ? 3d : side<1500 || input.Height<170 ? 2d : 1d;
            scale=Math.Min(scale,(limit-2*edge)/(double)side);
            scale=Math.Min(scale,Math.Sqrt(12000000d/((double)input.Width*input.Height)));
            int w=Math.Max(1,(int)(input.Width*scale)), h=Math.Max(1,(int)(input.Height*scale));
            int pw=Math.Max(144,w+2*edge), ph=Math.Max(144,h+2*edge);
            var padded=new Bitmap(pw,ph,Pixels.Format);
            var corners=new[]{input.GetPixel(0,0),input.GetPixel(input.Width-1,0),
                input.GetPixel(0,input.Height-1),input.GetPixel(input.Width-1,input.Height-1)};
            using(var g=Graphics.FromImage(padded))
            using(var scaled=Pixels.Resize(input,w,h))
            {
                g.Clear(corners.Average(c=>c.GetBrightness())<0.45 ? Color.Black:Color.White);
                g.DrawImageUnscaled(scaled,(pw-w)/2,(ph-h)/2);
            }
            return padded;
        }
        public static string NormalizeLine(string text)
        {
            // Do not remove normal spaces in English or between unrelated columns.
            const string cjk=@"\u3040-\u30ff\u3400-\u9fff\uf900-\ufaff\uff01-\uff60\u3000-\u303f";
            var t=Regex.Replace(text.Trim(),@"(?<=["+cjk+@"])\s+(?=["+cjk+@"])",String.Empty);
            t=Regex.Replace(t,@"(?<=[（【《“‘])\s+|\s+(?=[。，：；！？、）】》”’])",String.Empty);
            return t;
        }
        static string JoinWords(OcrLine line)
        {
            // Chinese OCR can break a single number into several words, especially narrow "1" glyphs.
            var words=line.Words;
            if(words.Count==0) return NormalizeLine(line.Text);
            double height=words.Max(w=>w.BoundingRect.Height);
            var output=new System.Text.StringBuilder();
            OcrWord last=null;
            foreach(var word in words)
            {
                if(String.IsNullOrEmpty(word.Text)) continue;
                if(last!=null)
                {
                    char a=last.Text[last.Text.Length-1], b=word.Text[0];
                    double gap=word.BoundingRect.Left-last.BoundingRect.Right;
                    bool digits=Char.IsDigit(a) && Char.IsDigit(b);
                    bool cjk=a>=0x3000 && b>=0x3000;
                    bool adjacent=(digits && gap<height*0.37) || (cjk && gap<height*0.27)
                        || (gap<=height*0.08 && (a>=0x3000 || b>=0x3000 || Char.IsPunctuation(b) || Char.IsPunctuation(a)));
                    if(!adjacent) output.Append(' ');
                }
                output.Append(word.Text);
                last=word;
            }
            return Regex.Replace(output.ToString().Trim(),@"(?<=[（【《“‘])\s+|\s+(?=[。，：；！？、）】》”’])",String.Empty);
        }
        public static async Task<string> ReadAsync(Bitmap input,string tag)
        {
            OcrEngine engine=null;
            if(!String.IsNullOrEmpty(tag)) engine=OcrEngine.TryCreateFromLanguage(new Language(tag));
            else engine=OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null) throw new InvalidOperationException("未找到对应的文字识别语言，请在 Windows 语言设置中添加。");
            using(var view=Prepare(input))
            using(var software=new SoftwareBitmap(BitmapPixelFormat.Bgra8,view.Width,view.Height,BitmapAlphaMode.Ignore))
            {
                using(var bytes=new DataWriter())
                {
                    bytes.WriteBytes(Pixels.Bytes(view));
                    software.CopyFromBuffer(bytes.DetachBuffer());
                }
                var result=await WindowsTask.Await(engine.RecognizeAsync(software)).ConfigureAwait(false);
                return String.Join(Environment.NewLine,result.Lines.Select(JoinWords));
            }
        }
    }
}
