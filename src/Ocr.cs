using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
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
        const string CjkRange=@"\u3040-\u30ff\u3400-\u9fff\uf900-\ufaff\uff01-\uff60\u3000-\u303f";
        const string HanRange=@"\u3400-\u9fff\uf900-\ufaff";

        static readonly Regex rxCjkSpace=new Regex(@"(?<=["+CjkRange+@"])\s+(?=["+CjkRange+@"])",RegexOptions.Compiled);
        static readonly Regex rxCjkPunctSpace=new Regex(@"(?<=[（【《“‘])\s+|\s+(?=[。，：；！？、）】》”’])",RegexOptions.Compiled);
        static readonly Regex rxTimeColon=new Regex(@"(?<=\d)\s*[：:]\s*(?=\d)",RegexOptions.Compiled);
        static readonly Regex rxAsciiFullColon=new Regex(@"(?<=[A-Za-z0-9])\s*：(?=\s|[A-Za-z0-9/])",RegexOptions.Compiled);
        static readonly Regex rxDecimalDot=new Regex(@"(?<=\d)\s*[．.]\s*(?=\d)",RegexOptions.Compiled);
        static readonly Regex rxVersionPrefix=new Regex(@"(?<![A-Za-z])([vV])\s+(?=\d+\.\d)",RegexOptions.Compiled);
        static readonly Regex rxVersionOne=new Regex(@"(?<![A-Za-z])([vV])l(?=\.\d)",RegexOptions.Compiled);
        static readonly Regex rxVersionComma=new Regex(@"(?<![A-Za-z])([vV])([l\d]+)\s*，\s*(\d+)\s*，\s*(\d+)",RegexOptions.Compiled);
        static readonly Regex rxPercentComma=new Regex(@"(?<=\b\d+)\s*，\s*(\d+)\s*(?=[％%])",RegexOptions.Compiled);
        static readonly Regex rxZeroDecimalComma=new Regex(@"(?<![\d.])0\s*，\s*(\d{1,4})\b(?!\s*，)",RegexOptions.Compiled);
        static readonly Regex rxDateGluedTime=new Regex(@"(?<=\b\d{4}[-/.·]\d{2}[-/.·]\d{2})(?=\d{2}:\d{2})",RegexOptions.Compiled);
        static readonly Regex rxFileExtDot=new Regex(@"(?<=[A-Za-z0-9_])\s*[．.]\s*(?=[a-z0-9]{1,5}\b)",RegexOptions.Compiled);
        static readonly Regex rxPercent=new Regex(@"(?<=\d)\s*[％%]",RegexOptions.Compiled);
        static readonly Regex rxDimension=new Regex(@"(?<=\d)\s*([xX×])\s*(?=\d)",RegexOptions.Compiled);
        static readonly Regex rxUnderscore=new Regex(@"(?<=[A-Za-z0-9])\s*_\s*(?=[A-Za-z0-9])",RegexOptions.Compiled);
        static readonly Regex rxDateSlash=new Regex(@"(?<=\d)\s*/\s*(?=\d)",RegexOptions.Compiled);
        static readonly Regex rxPathSlash=new Regex(@"(?<=[A-Za-z0-9_.])\s*/\s*(?=[A-Za-z0-9_]+\.[A-Za-z0-9]{1,5}\b)",RegexOptions.Compiled);
        static readonly Regex rxCodeHyphen=new Regex(@"(?<=[A-Z0-9])\s-\s?(?=[A-Z0-9"+HanRange+@"])|(?<=[A-Z0-9])\s?-\s(?=[A-Z0-9"+HanRange+@"])",RegexOptions.Compiled);
        static readonly Regex rxCjkHyphen=new Regex(@"(?<=["+HanRange+@"])\s?-\s?(?=[A-Z0-9"+HanRange+@"])",RegexOptions.Compiled);
        static readonly Regex rxMultiSpace=new Regex(@" {2,}",RegexOptions.Compiled);

        // Broken CJK radical fragments & rare OCR misread artifacts
        static readonly HashSet<char> BrokenFragments=new HashSet<char>("亻刂艹氵犭丷冫阝讠饣牜卩彡彳忄扌攵歹殳禸虍襾乜劐奩洹苤".ToCharArray());
        static readonly HashSet<char> EdgeArtifactChars=new HashSet<char>("|Il[]「」_—-·•'`~!".ToCharArray());

        sealed class ImageProfile
        {
            public int Width;
            public int Height;
            public byte[] Bgra;
            public Color BorderColor;
            public double BorderLuma;
            public double BorderStd;
            public int BorderSat;
            public bool DarkBg;
            public bool LightInk;
            public bool UniformBg;
            public bool ColoredBg;
            public bool LowContrast;
            public bool Aliased;
            public double GlyphHeight;
            public double UpSpan;
            public double DownSpan;
            public double MaxColorDist;
        }

        sealed class PreparedView : IDisposable
        {
            public Bitmap Image;
            public Rectangle ContentRect;
            public double Scale;
            public void Dispose()
            {
                if(Image!=null){Image.Dispose();Image=null;}
            }
        }

        sealed class WordBox
        {
            public string Text;
            public double Left;
            public double Top;
            public double Right;
            public double Bottom;
            public double Width { get { return Right-Left; } }
            public double Height { get { return Bottom-Top; } }
            public double MidY { get { return (Top+Bottom)*0.5; } }
        }

        sealed class LineBox
        {
            public readonly List<WordBox> Words=new List<WordBox>();
            public double Left;
            public double Top;
            public double Right;
            public double Bottom;
            public double Height { get { return Math.Max(1.0,Bottom-Top); } }
            public double MidY { get { return (Top+Bottom)*0.5; } }
            public void RecomputeBounds()
            {
                Left=Words.Min(w=>w.Left);
                Top=Words.Min(w=>w.Top);
                Right=Words.Max(w=>w.Right);
                Bottom=Words.Max(w=>w.Bottom);
            }
        }

        sealed class Candidate
        {
            public string Text;
            public int PassKind; // 0=PassA(Color), 1=PassB(Normalized), 2=PassC(Rescue)
            public double BaseScore;
            public double FinalScore;
            public int ValidChars;
            public int GarbageChars;
            public int LineCount;
            public double Coverage;
            public string CompactKey;
        }

        public static List<ReadLanguage> Installed()
        {
            return OcrEngine.AvailableRecognizerLanguages
                .OrderBy(l=>l.LanguageTag.StartsWith("zh-Hans")?0:l.LanguageTag.StartsWith("zh")?1:2)
                .Select(l=>new ReadLanguage{Tag=l.LanguageTag,Name=l.NativeName}).ToList();
        }

        public static string NormalizeLine(string text)
        {
            if(String.IsNullOrEmpty(text)) return String.Empty;
            var t=text.Trim();
            if(t.Length==0) return String.Empty;
            t=CleanTechnicalTokens(t);
            t=rxCjkSpace.Replace(t,String.Empty);
            t=rxCjkPunctSpace.Replace(t,String.Empty);
            t=rxMultiSpace.Replace(t," ");
            return t.Trim();
        }

        static string CleanTechnicalTokens(string t)
        {
            // Normalize fullwidth numeric/code punctuation emitted by zh-Hans OcrEngine.
            t=rxTimeColon.Replace(t,":");
            t=rxAsciiFullColon.Replace(t,":");
            t=rxVersionComma.Replace(t,m=>{
                string major=m.Groups[2].Value=="l"?"1":m.Groups[2].Value;
                return m.Groups[1].Value+major+"."+m.Groups[3].Value+"."+m.Groups[4].Value;
            });
            t=rxPercentComma.Replace(t,".$1");
            t=rxZeroDecimalComma.Replace(t,"0.$1");
            t=rxDecimalDot.Replace(t,".");
            t=rxDateGluedTime.Replace(t," ");
            t=rxVersionPrefix.Replace(t,"$1");
            t=rxVersionOne.Replace(t,"${1}1");
            t=rxFileExtDot.Replace(t,".");
            t=rxPercent.Replace(t,"%");
            t=rxDimension.Replace(t,"$1");
            t=rxUnderscore.Replace(t,"_");
            t=rxDateSlash.Replace(t,"/");
            t=rxPathSlash.Replace(t,"/");
            t=rxCodeHyphen.Replace(t,"-");
            t=rxCjkHyphen.Replace(t,"-");
            return t;
        }

        static byte ClampByte(double v)
        {
            return v<=0d?(byte)0:v>=255d?(byte)255:(byte)(v+0.5d);
        }

        static ImageProfile Analyze(Bitmap input)
        {
            int w=input.Width,h=input.Height;
            byte[] bgra=Pixels.Bytes(input);
            var rs=new List<byte>(256);
            var gs=new List<byte>(256);
            var bs=new List<byte>(256);

            int stepX=Math.Max(1,w/64);
            int stepY=Math.Max(1,h/64);
            int insetX=w>=16?1:0;
            int insetY=h>=16?1:0;
            for(int x=0;x<w;x+=stepX)
            {
                int top=(insetY*w+x)*4;
                int bot=((h-1-insetY)*w+x)*4;
                bs.Add(bgra[top]);gs.Add(bgra[top+1]);rs.Add(bgra[top+2]);
                bs.Add(bgra[bot]);gs.Add(bgra[bot+1]);rs.Add(bgra[bot+2]);
            }
            for(int y=0;y<h;y+=stepY)
            {
                int left=(y*w+insetX)*4;
                int right=(y*w+(w-1-insetX))*4;
                bs.Add(bgra[left]);gs.Add(bgra[left+1]);rs.Add(bgra[left+2]);
                bs.Add(bgra[right]);gs.Add(bgra[right+1]);rs.Add(bgra[right+2]);
            }
            rs.Sort();gs.Sort();bs.Sort();
            int mid=rs.Count/2;
            byte mr=rs[mid],mg=gs[mid],mb=bs[mid];
            double sumSq=0;
            for(int i=0;i<rs.Count;i++)
            {
                double dr=rs[i]-mr,dg=gs[i]-mg,db=bs[i]-mb;
                sumSq+=0.30*dr*dr+0.59*dg*dg+0.11*db*db;
            }
            double borderStd=Math.Sqrt(sumSq/Math.Max(1,rs.Count));
            double borderLuma=0.299*mr+0.587*mg+0.114*mb;
            int borderSat=Math.Max(mr,Math.Max(mg,mb))-Math.Min(mr,Math.Min(mg,mb));

            int[] lumaHist=new int[256];
            int[] distHist=new int[256];
            int totalSamples=0;
            int stride=Math.Max(1,(int)Math.Sqrt((double)w*h/250000.0));
            for(int y=0;y<h;y+=stride)
            {
                int row=y*w;
                for(int x=0;x<w;x+=stride)
                {
                    int p=(row+x)*4;
                    int b=bgra[p],g=bgra[p+1],r=bgra[p+2];
                    int luma=(77*r+150*g+29*b)>>8;
                    lumaHist[luma]++;
                    double dr=r-mr,dg=g-mg,db=b-mb;
                    int dist=(int)Math.Min(255.0,Math.Sqrt(0.30*dr*dr+0.59*dg*dg+0.11*db*db));
                    distHist[dist]++;
                    totalSamples++;
                }
            }
            int p02=Percentile(lumaHist,totalSamples,0.02);
            int p98=Percentile(lumaHist,totalSamples,0.98);
            int p99Dist=Percentile(distHist,totalSamples,0.992);

            bool darkBg=borderLuma<128.0;
            double upSpan=Math.Max(0,p98-borderLuma);
            double downSpan=Math.Max(0,borderLuma-p02);
            bool lightInk=darkBg ? (upSpan>=downSpan*0.60) : (upSpan>downSpan*1.35 && borderSat>=24);
            bool uniformBg=borderStd<26.0;
            bool coloredBg=borderSat>=28;
            bool lowContrast=Math.Max(upSpan,downSpan)<115.0 && p99Dist<130;

            int strongInk=0,midTone=0;
            double inkRange=Math.Max(20.0,lightInk?upSpan:downSpan);
            for(int i=0;i<256;i++)
            {
                double d=lightInk?(i-borderLuma):(borderLuma-i);
                if(d>=inkRange*0.72) strongInk+=lumaHist[i];
                else if(d>=inkRange*0.22 && d<inkRange*0.72) midTone+=lumaHist[i];
            }
            bool aliased=uniformBg && !lowContrast && strongInk>=12 && midTone<strongInk*0.22;

            double glyphHeight=EstimateGlyphHeight(bgra,w,h,Math.Max(upSpan,Math.Max(downSpan,p99Dist)));

            return new ImageProfile
            {
                Width=w,
                Height=h,
                Bgra=bgra,
                BorderColor=Color.FromArgb(255,mr,mg,mb),
                BorderLuma=borderLuma,
                BorderStd=borderStd,
                BorderSat=borderSat,
                DarkBg=darkBg,
                LightInk=lightInk,
                UniformBg=uniformBg,
                ColoredBg=coloredBg,
                LowContrast=lowContrast,
                Aliased=aliased,
                GlyphHeight=glyphHeight,
                UpSpan=upSpan,
                DownSpan=downSpan,
                MaxColorDist=p99Dist
            };
        }

        static int Percentile(int[] hist,int total,double fraction)
        {
            if(total<=0) return 0;
            int target=Math.Max(1,(int)Math.Ceiling(total*fraction));
            int acc=0;
            for(int i=0;i<hist.Length;i++)
            {
                acc+=hist[i];
                if(acc>=target) return i;
            }
            return hist.Length-1;
        }

        static double EstimateGlyphHeight(byte[] bgra,int w,int h,double contrastSpan)
        {
            if(w<4 || h<6) return Math.Max(8.0,h*0.7);
            int diffThresh=Math.Max(12,Math.Min(28,(int)(contrastSpan*0.28)));
            int stepX=Math.Max(1,w/640);
            int[] edges=new int[h];
            int peak=0;
            for(int y=0;y<h;y++)
            {
                int row=y*w;
                int count=0;
                for(int x=stepX;x<w;x+=stepX)
                {
                    int p1=(row+x-stepX)*4,p2=(row+x)*4;
                    int dr=Math.Abs(bgra[p2+2]-bgra[p1+2]);
                    int dg=Math.Abs(bgra[p2+1]-bgra[p1+1]);
                    int db=Math.Abs(bgra[p2]-bgra[p1]);
                    if(dr>=diffThresh || dg>=diffThresh || db>=diffThresh) count++;
                }
                edges[y]=count;
                if(count>peak) peak=count;
            }
            if(peak<2) return h<=48 ? Math.Max(10.0,h*0.58) : 16.0;
            int rowThresh=Math.Max(2,Math.Min(6,peak/14));
            var heights=new List<int>();
            for(int y=0;y<h;)
            {
                if(edges[y]<rowThresh){y++;continue;}
                int start=y,last=y++;
                while(y<h && y-last<=2)
                {
                    if(edges[y]>=rowThresh) last=y;
                    y++;
                }
                int band=last-start+1;
                if(band>=5 && band<=110) heights.Add(band);
            }
            if(heights.Count==0) return h<=48 ? Math.Max(10.0,h*0.58) : 16.0;
            heights.Sort();
            int idx=heights.Count/3;
            return Math.Max(8.0,heights[idx]);
        }

        // Snap to clean integer/half-integer scales so grid-fitted 1px UI stems do not suffer moire phase aliasing.
        static double PickCleanScale(int w,int h,double desired,double maxPixels)
        {
            double[] steps={1.0,1.5,2.0,2.5,3.0,4.0};
            double chosen=steps[0];
            double bestDist=Math.Abs(desired-chosen);
            for(int i=1;i<steps.Length;i++)
            {
                double d=Math.Abs(desired-steps[i]);
                if(d<=bestDist){bestDist=d;chosen=steps[i];}
            }
            int limit=(int)OcrEngine.MaxImageDimension;
            int maxSide=Math.Max(w,h);
            double cap=(limit-160)/(double)Math.Max(1,maxSide);
            cap=Math.Min(cap,Math.Sqrt(maxPixels/Math.Max(1.0,(double)w*h)));
            if(cap<1.0) return Math.Max(0.05,cap);
            if(chosen>cap)
            {
                chosen=1.0;
                for(int i=steps.Length-1;i>=0;i--)
                {
                    if(steps[i]<=cap){chosen=steps[i];break;}
                }
                if(chosen==1.0 && cap>1.15) chosen=cap;
            }
            return Math.Max(1.0,chosen);
        }

        static Bitmap ResizeWithMode(Bitmap input,int w,int h,InterpolationMode mode)
        {
            if(input.Width==w && input.Height==h) return Pixels.Copy(input);
            Pixels.CheckSize(w,h);
            var b=new Bitmap(w,h,Pixels.Format);
            using(var g=Graphics.FromImage(b))
            using(var attrs=new ImageAttributes())
            {
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode=mode;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(input,new Rectangle(0,0,w,h),0,0,input.Width,input.Height,GraphicsUnit.Pixel,attrs);
            }
            return b;
        }

        static PreparedView WrapPadded(Bitmap scaled,Color padColor,double scale,double glyphHeight)
        {
            int sw=scaled.Width,sh=scaled.Height;
            int edge=Math.Max(28,Math.Min(88,(int)Math.Round(Math.Max(glyphHeight*scale*1.15,Math.Min(sw,sh)*0.28))));
            int limit=(int)OcrEngine.MaxImageDimension;
            int maxEdge=Math.Max(4,(limit-Math.Max(sw,sh))/2);
            edge=Math.Min(edge,maxEdge);
            int pw=Math.Min(limit,Math.Max(160,sw+2*edge));
            int ph=Math.Min(limit,Math.Max(144,sh+2*edge));
            int ox=(pw-sw)/2,oy=(ph-sh)/2;
            var padded=new Bitmap(pw,ph,Pixels.Format);
            using(var g=Graphics.FromImage(padded))
            {
                g.Clear(padColor);
                g.DrawImageUnscaled(scaled,ox,oy);
            }
            return new PreparedView
            {
                Image=padded,
                ContentRect=new Rectangle(ox,oy,sw,sh),
                Scale=scale
            };
        }

        // Pass A: Clean border-matched upscaled RGB preserving native color & antialiasing.
        static PreparedView BuildColorView(Bitmap input,ImageProfile prof,double scale)
        {
            int sw=Math.Max(1,(int)Math.Round(prof.Width*scale));
            int sh=Math.Max(1,(int)Math.Round(prof.Height*scale));
            using(var scaled=ResizeWithMode(input,sw,sh,InterpolationMode.HighQualityBicubic))
                return WrapPadded(scaled,prof.BorderColor,scale,prof.GlyphHeight);
        }

        // Pass B / C: Crisp dark-ink-on-pure-white normalized grayscale (with linear non-clipping antialias preservation).
        static PreparedView BuildNormalizedView(ImageProfile prof,double scale,InterpolationMode interp,
            double unsharpAmount,double gamma,bool localNorm)
        {
            int w=prof.Width,h=prof.Height;
            byte[] src=prof.Bgra;
            byte[] normBytes=new byte[w*h*4];

            if(localNorm && !prof.UniformBg)
            {
                BuildLocalNormalizedBytes(prof,normBytes,gamma);
            }
            else
            {
                double bgLuma=prof.BorderLuma;
                int bgR=prof.BorderColor.R,bgG=prof.BorderColor.G,bgB=prof.BorderColor.B;
                bool lightInk=prof.LightInk;
                // Use pure perceptual luma on neutral surfaces (ClearType-safe), folding in chromatic distance
                // only when the background is saturated or chromatic ink has weak luminance contrast.
                bool useChroma=prof.ColoredBg || (Math.Max(prof.UpSpan,prof.DownSpan)<115.0 && prof.MaxColorDist>Math.Max(prof.UpSpan,prof.DownSpan)+18.0);

                float[] ink=new float[w*h];
                int[] hist=new int[256];
                double maxInk=0;
                for(int i=0,p=0;i<ink.Length;i++,p+=4)
                {
                    double b=src[p],g=src[p+1],r=src[p+2];
                    double luma=0.299*r+0.587*g+0.114*b;
                    double val=lightInk?Math.Max(0.0,luma-bgLuma):Math.Max(0.0,bgLuma-luma);
                    if(useChroma)
                    {
                        double dr=r-bgR,dg=g-bgG,db=b-bgB;
                        double cdist=Math.Sqrt(0.30*dr*dr+0.59*dg*dg+0.11*db*db);
                        if(cdist>val) val=cdist;
                    }
                    ink[i]=(float)val;
                    if(val>maxInk) maxInk=val;
                    hist[(int)Math.Min(255.0,val)]++;
                }

                // Preserve the full antialiased gray profile up to ~97% of maxInk so tight glyph counters never clog.
                int p996=Percentile(hist,ink.Length,0.996);
                double hi=Math.Max(18.0,Math.Max(p996,maxInk*0.96));
                double lo=Math.Min(hi*0.03,3.0);
                double span=Math.Max(12.0,hi-lo);

                for(int i=0,p=0;i<ink.Length;i++,p+=4)
                {
                    double t=(ink[i]-lo)/span;
                    if(t<0.0) t=0.0; else if(t>1.0) t=1.0;
                    if(Math.Abs(gamma-1.0)>0.01) t=Math.Pow(t,gamma);
                    byte v=ClampByte(255.0*(1.0-t));
                    normBytes[p]=v;normBytes[p+1]=v;normBytes[p+2]=v;normBytes[p+3]=255;
                }
            }

            int sw=Math.Max(1,(int)Math.Round(w*scale));
            int sh=Math.Max(1,(int)Math.Round(h*scale));

            using(var norm1x=new Bitmap(w,h,Pixels.Format))
            {
                var bits=norm1x.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,Pixels.Format);
                try{Marshal.Copy(normBytes,0,bits.Scan0,normBytes.Length);}
                finally{norm1x.UnlockBits(bits);}

                using(var scaled=ResizeWithMode(norm1x,sw,sh,interp))
                {
                    var view=WrapPadded(scaled,Color.White,scale,prof.GlyphHeight);
                    if(unsharpAmount>0.01 && scale>=1.5)
                        ApplyUnsharpGray(view.Image,unsharpAmount,3.0);
                    return view;
                }
            }
        }

        static void BuildLocalNormalizedBytes(ImageProfile prof,byte[] dest,double gamma)
        {
            int w=prof.Width,h=prof.Height;
            byte[] src=prof.Bgra;
            int n=w*h;
            byte[] luma=new byte[n];
            for(int i=0,p=0;i<n;i++,p+=4)
                luma[i]=(byte)((77*src[p+2]+150*src[p+1]+29*src[p])>>8);

            int radius=Math.Max(10,Math.Min(48,(int)Math.Round(prof.GlyphHeight*1.6)));
            int stride=w+1;
            long[] integral=new long[(h+1)*stride];
            for(int y=0;y<h;y++)
            {
                long rowSum=0;
                int srcRow=y*w,curRow=(y+1)*stride,prevRow=y*stride;
                for(int x=0;x<w;x++)
                {
                    rowSum+=luma[srcRow+x];
                    integral[curRow+x+1]=integral[prevRow+x+1]+rowSum;
                }
            }

            for(int y=0;y<h;y++)
            {
                int y0=Math.Max(0,y-radius),y1=Math.Min(h-1,y+radius);
                int r0=y0*stride,r1=(y1+1)*stride;
                int row=y*w;
                for(int x=0;x<w;x++)
                {
                    int x0=Math.Max(0,x-radius),x1=Math.Min(w-1,x+radius);
                    long sum=integral[r1+x1+1]-integral[r0+x1+1]-integral[r1+x0]+integral[r0+x0];
                    int area=(x1-x0+1)*(y1-y0+1);
                    double localMean=(double)sum/area;
                    double cur=luma[row+x];
                    double diff=localMean<122.0 ? Math.Max(0.0,cur-localMean) : Math.Max(0.0,localMean-cur);
                    double t=(diff-6.0)/72.0;
                    if(t<0.0) t=0.0; else if(t>1.0) t=1.0;
                    if(Math.Abs(gamma-1.0)>0.01) t=Math.Pow(t,gamma);
                    byte v=ClampByte(255.0*(1.0-t));
                    int p=(row+x)*4;
                    dest[p]=v;dest[p+1]=v;dest[p+2]=v;dest[p+3]=255;
                }
            }
        }

        static void ApplyUnsharpGray(Bitmap bmp,double amount,double threshold)
        {
            int w=bmp.Width,h=bmp.Height,n=w*h;
            byte[] buf=Pixels.Bytes(bmp);
            byte[] g0=new byte[n];
            for(int i=0,p=0;i<n;i++,p+=4) g0[i]=buf[p];
            float[] tmp=new float[n];
            float[] blur=new float[n];
            for(int y=0;y<h;y++)
            {
                int row=y*w;
                for(int x=0;x<w;x++)
                {
                    int xm=x>0?x-1:0,xp=x+1<w?x+1:w-1;
                    tmp[row+x]=(g0[row+xm]+2f*g0[row+x]+g0[row+xp])*0.25f;
                }
            }
            for(int y=0;y<h;y++)
            {
                int ym=(y>0?y-1:0)*w,y0=y*w,yp=(y+1<h?y+1:h-1)*w;
                for(int x=0;x<w;x++)
                    blur[y0+x]=(tmp[ym+x]+2f*tmp[y0+x]+tmp[yp+x])*0.25f;
            }
            for(int i=0,p=0;i<n;i++,p+=4)
            {
                double diff=g0[i]-blur[i];
                if(Math.Abs(diff)<threshold) continue;
                byte v=ClampByte(g0[i]+amount*diff);
                buf[p]=v;buf[p+1]=v;buf[p+2]=v;buf[p+3]=255;
            }
            var bits=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,Pixels.Format);
            try{Marshal.Copy(buf,0,bits.Scan0,buf.Length);}
            finally{bmp.UnlockBits(bits);}
        }

        static bool IsCjkChar(char c)
        {
            return (c>=0x3040 && c<=0x30FF) || (c>=0x3400 && c<=0x9FFF) || (c>=0xF900 && c<=0xFAFF);
        }

        static bool IsConnector(char c)
        {
            return c=='.' || c=='．' || c=='-' || c=='/' || c=='\\' || c=='_' || c=='×';
        }

        static bool IsClosingPunct(char c)
        {
            return c==')' || c==']' || c=='}' || c=='）' || c=='】' || c=='》' || c=='”' || c=='’' ||
                c=='。' || c=='，' || c=='；' || c=='！' || c=='？' || c=='、' || c==',' || c==';' || c=='!' || c=='?';
        }

        static bool IsOpeningPunct(char c)
        {
            return c=='(' || c=='[' || c=='{' || c=='（' || c=='【' || c=='《' || c=='“' || c=='‘';
        }

        static bool IsEdgeArtifact(WordBox word,Rectangle content,double medianH)
        {
            double cx=(word.Left+word.Right)*0.5;
            double cy=(word.Top+word.Bottom)*0.5;
            if(cx<content.Left-2 || cx>content.Right+2 || cy<content.Top-2 || cy>content.Bottom+2)
                return true;
            if(word.Text.Length==1 && EdgeArtifactChars.Contains(word.Text[0]))
            {
                bool touchesLeft=word.Left<=content.Left+2.5;
                bool touchesRight=word.Right>=content.Right-2.5;
                bool touchesTop=word.Top<=content.Top+2.5;
                bool touchesBottom=word.Bottom>=content.Bottom-2.5;
                if((touchesLeft || touchesRight) && word.Width<=Math.Max(4.0,word.Height*0.28) && word.Text[0]=='|')
                    return true;
                if((touchesLeft || touchesRight) && word.Width<=Math.Max(3.5,medianH*0.22) && word.Height>medianH*1.35)
                    return true;
                if((touchesTop || touchesBottom) && word.Height<=Math.Max(3.5,medianH*0.28))
                    return true;
            }
            return false;
        }

        static string JoinRowWords(List<WordBox> words)
        {
            if(words.Count==0) return String.Empty;
            var heights=words.Select(w=>w.Height).OrderBy(v=>v).ToList();
            double h=Math.Max(1.0,heights[heights.Count/2]);
            var output=new StringBuilder();
            WordBox last=null;
            for(int i=0;i<words.Count;i++)
            {
                var word=words[i];
                if(String.IsNullOrEmpty(word.Text)) continue;
                if(last!=null)
                {
                    char a=last.Text[last.Text.Length-1],b=word.Text[0];
                    double gap=word.Left-last.Right;
                    bool cjkA=IsCjkChar(a),cjkB=IsCjkChar(b);
                    bool digA=Char.IsDigit(a),digB=Char.IsDigit(b);
                    bool letA=Char.IsLetter(a),letB=Char.IsLetter(b);
                    bool splitOne=(last.Text=="1" || (word.Text=="1" && last.Text.Length<=2));

                    bool adjacent=false;
                    if(cjkA && cjkB)
                    {
                        // Join intra-word CJK characters while preserving intentional space between CJK columns.
                        adjacent=gap<h*0.24;
                    }
                    else if(digA && digB)
                    {
                        // Join OCR-split digits (especially narrow '1' in "16", "18") without gluing separate dates & times.
                        double limit=splitOne?h*0.38:h*0.18;
                        adjacent=gap<limit;
                    }
                    else if((letA || digA) && (letB || digB))
                    {
                        adjacent=gap<h*0.14;
                    }
                    else if(IsOpeningPunct(a) || IsClosingPunct(b))
                    {
                        adjacent=gap<h*0.55;
                    }
                    else if((a==':' || a=='：') || (b==':' || b=='：'))
                    {
                        // Tight before colon; after colon only glue for timestamps/URLs/CJK labels with tight gap.
                        if(b==':' || b=='：') adjacent=gap<h*0.45;
                        else adjacent=(digB || b=='/') ? gap<h*0.48 : gap<h*0.14;
                    }
                    else if((b=='%' || b=='％' || b=='°' || b=='℃') && digA)
                    {
                        adjacent=gap<h*0.55;
                    }
                    else if(IsConnector(a) || IsConnector(b))
                    {
                        bool sentenceDot=(a=='.' && Char.IsUpper(b) && gap>h*0.15);
                        double limit=(a=='/' || b=='/') ? h*0.35 : h*0.42;
                        adjacent=!sentenceDot && gap<limit;
                    }
                    else if(gap<=h*0.09 && (cjkA || cjkB || Char.IsPunctuation(a) || Char.IsPunctuation(b)))
                    {
                        adjacent=true;
                    }
                    if(!adjacent) output.Append(' ');
                }
                output.Append(word.Text);
                last=word;
            }
            string raw=output.ToString().Trim();
            raw=rxCjkPunctSpace.Replace(raw,String.Empty);
            raw=CleanTechnicalTokens(raw);
            return raw.Trim();
        }

        static Candidate ExtractCandidate(OcrResult result,PreparedView view,int passKind)
        {
            var rawWords=new List<WordBox>();
            foreach(var line in result.Lines)
            {
                foreach(var w in line.Words)
                {
                    if(String.IsNullOrWhiteSpace(w.Text)) continue;
                    var r=w.BoundingRect;
                    rawWords.Add(new WordBox{Text=w.Text,Left=r.Left,Top=r.Top,Right=r.Left+r.Width,Bottom=r.Top+r.Height});
                }
            }
            double medianH=16.0;
            if(rawWords.Count>0)
            {
                var hs=rawWords.Select(w=>w.Height).OrderBy(v=>v).ToList();
                medianH=Math.Max(4.0,hs[hs.Count/2]);
            }

            var segments=new List<LineBox>();
            foreach(var line in result.Lines)
            {
                var seg=new LineBox();
                foreach(var w in line.Words)
                {
                    if(String.IsNullOrWhiteSpace(w.Text)) continue;
                    var r=w.BoundingRect;
                    var wb=new WordBox{Text=w.Text,Left=r.Left,Top=r.Top,Right=r.Left+r.Width,Bottom=r.Top+r.Height};
                    if(IsEdgeArtifact(wb,view.ContentRect,medianH)) continue;
                    seg.Words.Add(wb);
                }
                if(seg.Words.Count>0)
                {
                    seg.Words.Sort((a,b)=>a.Left.CompareTo(b.Left));
                    seg.RecomputeBounds();
                    segments.Add(seg);
                }
            }

            segments.Sort((a,b)=>{
                int cmp=a.Top.CompareTo(b.Top);
                return cmp!=0?cmp:a.Left.CompareTo(b.Left);
            });

            var rows=new List<LineBox>();
            foreach(var seg in segments)
            {
                LineBox target=null;
                foreach(var existing in rows)
                {
                    double overlapY=Math.Min(existing.Bottom,seg.Bottom)-Math.Max(existing.Top,seg.Top);
                    double minH=Math.Min(existing.Height,seg.Height);
                    bool sameBand=overlapY>=minH*0.50 || Math.Abs(existing.MidY-seg.MidY)<=minH*0.35;
                    if(!sameBand) continue;
                    double overlapX=Math.Min(existing.Right,seg.Right)-Math.Max(existing.Left,seg.Left);
                    double minW=Math.Min(existing.Right-existing.Left,seg.Right-seg.Left);
                    if(overlapX>minW*0.30) continue;
                    target=existing;
                    break;
                }
                if(target==null)
                {
                    rows.Add(seg);
                }
                else
                {
                    target.Words.AddRange(seg.Words);
                    target.Words.Sort((a,b)=>a.Left.CompareTo(b.Left));
                    target.RecomputeBounds();
                }
            }
            rows.Sort((a,b)=>a.Top.CompareTo(b.Top));

            var formattedLines=new List<string>();
            double wordArea=0;
            int validChars=0,garbageChars=0,tinyLatinFrags=0,brokenRadicals=0;
            foreach(var row in rows)
            {
                string lineText=JoinRowWords(row.Words);
                if(lineText.Length==0) continue;
                formattedLines.Add(lineText);
                foreach(var w in row.Words)
                {
                    wordArea+=w.Width*w.Height;
                    if(w.Text.Length==1 && BrokenFragments.Contains(w.Text[0])) brokenRadicals++;
                    if(w.Text.Length==1 && Char.IsLower(w.Text[0]) && w.Text[0]!='v' && w.Text[0]!='x' && w.Text[0]!='a') tinyLatinFrags++;
                }
            }

            string text=String.Join(Environment.NewLine,formattedLines);
            int punctChars=0;
            int openParen=0,openBracket=0,openBrace=0,openCjkParen=0;
            int unmatchedBrackets=0;
            int weirdSplitCount=0;
            for(int ci=0;ci<text.Length;ci++)
            {
                char c=text[ci];
                if(Char.IsWhiteSpace(c)) continue;
                if(IsCjkChar(c) || (c>='0' && c<='9') || (c>='A' && c<='Z') || (c>='a' && c<='z'))
                {
                    if(BrokenFragments.Contains(c)) garbageChars++;
                    else validChars++;
                    // Penalize a lone '1' wedged directly between CJK chars (common split of 认 -> 1人, 测 -> 1刂)
                    if(c=='1' && ci>0 && ci+1<text.Length && IsCjkChar(text[ci-1]) && IsCjkChar(text[ci+1]))
                        weirdSplitCount++;
                }
                else if(c=='(') openParen++;
                else if(c==')') { if(openParen>0){openParen--;punctChars++;} else unmatchedBrackets++; }
                else if(c=='[') openBracket++;
                else if(c==']') { if(openBracket>0){openBracket--;punctChars++;} else unmatchedBrackets++; }
                else if(c=='{') openBrace++;
                else if(c=='}') { if(openBrace>0){openBrace--;punctChars++;} else unmatchedBrackets++; }
                else if(c=='（') openCjkParen++;
                else if(c=='）') { if(openCjkParen>0){openCjkParen--;punctChars++;} else unmatchedBrackets++; }
                else if(".,:;!?-_/\\+%×°·，。：；！？、】【《》“”‘’".IndexOf(c)>=0)
                {
                    punctChars++;
                }
                else
                {
                    garbageChars++;
                }
            }
            unmatchedBrackets+=openParen+openBracket+openBrace+openCjkParen;

            double contentArea=Math.Max(1.0,(double)view.ContentRect.Width*view.ContentRect.Height);
            double coverage=Math.Min(1.0,wordArea/contentArea);

            double score=validChars*2.4 + punctChars*0.6 + coverage*14.0
                - garbageChars*5.0 - brokenRadicals*5.5 - unmatchedBrackets*5.5 - weirdSplitCount*4.5 - tinyLatinFrags*1.8;
            if(validChars>0)
            {
                double garbageRatio=(double)(garbageChars+brokenRadicals+unmatchedBrackets)/(validChars+garbageChars+brokenRadicals+unmatchedBrackets);
                score-=garbageRatio*26.0;
            }
            if(text.Length==0) score=-1000.0;

            string compact=Regex.Replace(text,@"\s+",String.Empty);
            return new Candidate
            {
                Text=text,
                PassKind=passKind,
                BaseScore=score,
                FinalScore=score,
                ValidChars=validChars,
                GarbageChars=garbageChars+brokenRadicals+unmatchedBrackets+weirdSplitCount,
                LineCount=formattedLines.Count,
                Coverage=coverage,
                CompactKey=compact
            };
        }

        static async Task<Candidate> RecognizePassAsync(OcrEngine engine,PreparedView view,int passKind)
        {
            using(var software=new SoftwareBitmap(BitmapPixelFormat.Bgra8,view.Image.Width,view.Image.Height,BitmapAlphaMode.Ignore))
            {
                using(var bytes=new DataWriter())
                {
                    bytes.WriteBytes(Pixels.Bytes(view.Image));
                    software.CopyFromBuffer(bytes.DetachBuffer());
                }
                var result=await WindowsTask.Await(engine.RecognizeAsync(software)).ConfigureAwait(false);
                return ExtractCandidate(result,view,passKind);
            }
        }

        static int EditDistance(string a,string b)
        {
            if(a.Length==0) return b.Length;
            if(b.Length==0) return a.Length;
            if(Math.Abs(a.Length-b.Length)>64 || a.Length>256 || b.Length>256)
                return Math.Abs(a.Length-b.Length)+16;
            int[] prev=new int[b.Length+1],curr=new int[b.Length+1];
            for(int j=0;j<=b.Length;j++) prev[j]=j;
            for(int i=1;i<=a.Length;i++)
            {
                curr[0]=i;
                for(int j=1;j<=b.Length;j++)
                {
                    int cost=a[i-1]==b[j-1]?0:1;
                    curr[j]=Math.Min(Math.Min(prev[j]+1,curr[j-1]+1),prev[j-1]+cost);
                }
                var tmp=prev;prev=curr;curr=tmp;
            }
            return prev[b.Length];
        }

        static double NormalizedDifference(string a,string b)
        {
            if(a==b) return 0.0;
            int maxLen=Math.Max(a.Length,b.Length);
            if(maxLen==0) return 0.0;
            return (double)EditDistance(a,b)/maxLen;
        }

        static Candidate ChooseBest(List<Candidate> candidates,ImageProfile prof)
        {
            if(candidates.Count==0) return null;
            int maxValid=candidates.Max(c=>c.ValidChars);
            for(int i=0;i<candidates.Count;i++)
            {
                var c=candidates[i];
                double bonus=0.0;
                // Gentle image-type tie-breaker (small enough never to override a clearly more complete/clean pass).
                if(prof.UniformBg && (prof.DarkBg || prof.ColoredBg || prof.LowContrast))
                {
                    if(c.PassKind==1) bonus+=1.2;
                }
                else if(!prof.UniformBg)
                {
                    if(c.PassKind==0) bonus+=2.0;
                }
                // Cross-pass consensus only between genuinely distinct pipelines (e.g. Color vs Normalized)
                // and only when the candidate didn't drop characters compared to the best pass.
                if(c.ValidChars>=maxValid)
                {
                    for(int j=0;j<candidates.Count;j++)
                    {
                        if(i==j || candidates[j].ValidChars==0) continue;
                        // Avoid two normalized passes gang-voting down a cleaner color pass that read more valid text
                        if(c.PassKind>0 && candidates[j].PassKind>0) continue;
                        double diff=NormalizedDifference(c.CompactKey,candidates[j].CompactKey);
                        if(diff<=0.06) bonus+=2.8;
                        else if(diff<=0.15) bonus+=1.0;
                    }
                }
                c.FinalScore=c.BaseScore+bonus;
            }
            return candidates.OrderByDescending(c=>c.FinalScore).First();
        }

        public static async Task<string> ReadAsync(Bitmap input,string tag)
        {
            if(input==null) throw new ArgumentNullException("input");
            OcrEngine engine=null;
            if(!String.IsNullOrEmpty(tag)) engine=OcrEngine.TryCreateFromLanguage(new Language(tag));
            else engine=OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null) throw new InvalidOperationException("未找到对应的文字识别语言，请在 Windows 语言设置中添加。");

            var prof=Analyze(input);
            var candidates=new List<Candidate>(3);

            // Pick a clean integer/half-integer scale targeting ~30-36px glyph height (avoids moire on 1px screen stems).
            double desiredScale=prof.GlyphHeight<=13.0 ? 3.0 : (prof.GlyphHeight<=16.5 ? 2.5 : (prof.GlyphHeight<=22.0 ? 2.0 : Math.Max(1.0,36.0/prof.GlyphHeight)));
            double primaryScale=PickCleanScale(prof.Width,prof.Height,desiredScale,14000000.0);

            // Pass A: Clean border-matched upscaled RGB
            Candidate passA;
            using(var viewA=BuildColorView(input,prof,primaryScale))
                passA=await RecognizePassAsync(engine,viewA,0).ConfigureAwait(false);
            candidates.Add(passA);

            // Pass B: Perceptual dark-on-white normalized grayscale (auto-inverts dark/colored surfaces & lifts low contrast)
            bool needPassB=prof.DarkBg || prof.ColoredBg || prof.LowContrast || prof.GlyphHeight<=18.0 ||
                passA.ValidChars<3 || passA.GarbageChars>0 || prof.UniformBg;
            Candidate passB=null;
            if(needPassB)
            {
                bool localNorm=!prof.UniformBg;
                using(var viewB=BuildNormalizedView(prof,primaryScale,InterpolationMode.HighQualityBicubic,0.0,1.0,localNorm))
                    passB=await RecognizePassAsync(engine,viewB,1).ConfigureAwait(false);
                candidates.Add(passB);
            }

            // Pass C: Adaptive orthogonal scale / filter rescue when passes disagree, look weak, or text is small/aliased/low-contrast
            bool hugeFrame=(long)prof.Width*prof.Height>3500000L;
            bool disagree=passB!=null && NormalizedDifference(passA.CompactKey,passB.CompactKey)>0.10;
            bool weak=Math.Max(passA.ValidChars,passB==null?0:passB.ValidChars)<4 ||
                Math.Min(passA.GarbageChars,passB==null?99:passB.GarbageChars)>0;
            bool tricky=!hugeFrame && (prof.Aliased || prof.LowContrast || prof.ColoredBg || prof.GlyphHeight<=14.0);

            if(disagree || weak || tricky)
            {
                // Orthogonal rescue pass: Bilinear (zero bicubic ringing) at complementary scale rescues ClearType, aliased, and low-contrast text.
                double altDesired=primaryScale>=2.8 ? 2.0 : (primaryScale<=2.1 ? 3.0 : 2.0);
                double altScale=PickCleanScale(prof.Width,prof.Height,altDesired,14000000.0);
                using(var viewC=BuildNormalizedView(prof,altScale,InterpolationMode.HighQualityBilinear,0.0,1.0,!prof.UniformBg))
                {
                    var passC=await RecognizePassAsync(engine,viewC,2).ConfigureAwait(false);
                    candidates.Add(passC);
                }
            }

            // Ultra-faint / blurry last-resort rescue ONLY when every prior pass produced empty text.
            if(!hugeFrame && candidates.Max(c=>c.ValidChars)==0)
            {
                double boostScale=PickCleanScale(prof.Width,prof.Height,Math.Max(3.0,primaryScale),14000000.0);
                using(var viewD=BuildNormalizedView(prof,boostScale,InterpolationMode.HighQualityBicubic,0.55,0.82,!prof.UniformBg))
                {
                    var passD=await RecognizePassAsync(engine,viewD,2).ConfigureAwait(false);
                    candidates.Add(passD);
                }
            }

            var best=ChooseBest(candidates,prof);
            return best==null?String.Empty:best.Text;
        }
    }
}
