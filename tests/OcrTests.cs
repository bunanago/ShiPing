using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;

namespace ShiPing
{
    internal static partial class TestSuite
    {
        static Bitmap RenderOcrFixture(string[] lines,string fontName,float size,Color bg,Color fg,
            FontStyle style=FontStyle.Regular,TextRenderingHint hint=TextRenderingHint.AntiAliasGridFit,
            int padX=12,int padY=8,int lineGap=6,int minW=0,int minH=0)
        {
            int w,h;
            using(var probe=new Bitmap(16,16,Pixels.Format))
            using(var g=Graphics.FromImage(probe))
            using(var font=new Font(fontName,size,style,GraphicsUnit.Pixel))
            {
                g.TextRenderingHint=hint;
                float maxW=0,totalH=0;
                for(int i=0;i<lines.Length;i++)
                {
                    var sz=g.MeasureString(lines[i],font,4000,StringFormat.GenericTypographic);
                    if(sz.Width>maxW) maxW=sz.Width;
                    totalH+=sz.Height+(i+1<lines.Length?lineGap:0);
                }
                w=Math.Max(minW,(int)Math.Ceiling(maxW)+padX*2+6);
                h=Math.Max(minH,(int)Math.Ceiling(totalH)+padY*2+4);
            }
            var bmp=new Bitmap(w,h,Pixels.Format);
            using(var g=Graphics.FromImage(bmp))
            using(var font=new Font(fontName,size,style,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(fg))
            {
                g.Clear(bg);
                g.TextRenderingHint=hint;
                float y=padY;
                for(int i=0;i<lines.Length;i++)
                {
                    g.DrawString(lines[i],font,brush,padX,y,StringFormat.GenericTypographic);
                    y+=g.MeasureString(lines[i],font,4000,StringFormat.GenericTypographic).Height+lineGap;
                }
            }
            return bmp;
        }

        static Bitmap RenderSwipeFixture(string[] rows,int targetRow,string fontName,float size,Color bg,Color fg,
            float startFrac,float endFrac,out CaptureSelection selection)
        {
            int lineGap=Math.Max(6,(int)Math.Round(size*0.55));
            int padX=18,padY=10;
            using(var full=RenderOcrFixture(rows,fontName,size,bg,fg,FontStyle.Regular,TextRenderingHint.AntiAliasGridFit,padX,padY,lineGap))
            {
                float rowHeight,textWidth;
                using(var g=Graphics.FromImage(full))
                using(var font=new Font(fontName,size,FontStyle.Regular,GraphicsUnit.Pixel))
                {
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    rowHeight=g.MeasureString(rows[targetRow],font,4000,StringFormat.GenericTypographic).Height;
                    textWidth=g.MeasureString(rows[targetRow],font,4000,StringFormat.GenericTypographic).Width;
                }
                int cy=(int)Math.Round(padY+targetRow*(rowHeight+lineGap)+rowHeight*0.5f);
                int x1=(int)Math.Round(padX+textWidth*startFrac);
                int x2=(int)Math.Round(padX+textWidth*endFrac);
                selection=TextSwipe.Select(full,new Point(x1,cy),new Point(x2,cy+1),1f,PickMode.Smart);
                return selection.Recognize && selection.Valid ? Pixels.Crop(full,selection.Bounds) : null;
            }
        }

        static int OcrEditDistance(string a,string b)
        {
            int n=a.Length,m=b.Length;
            var d=new int[n+1,m+1];
            for(int i=0;i<=n;i++) d[i,0]=i;
            for(int j=0;j<=m;j++) d[0,j]=j;
            for(int i=1;i<=n;i++)
                for(int j=1;j<=m;j++)
                    d[i,j]=Math.Min(Math.Min(d[i-1,j]+1,d[i,j-1]+1),d[i-1,j-1]+(a[i-1]==b[j-1]?0:1));
            return d[n,m];
        }

        static void ExtendedSwipeTests()
        {
            // NormalizeLine unit tests (pure string post-processing, always runs even if no OCR packs installed)
            Check(LocalOcr.NormalizeLine("  会议 时间  ")=="会议时间",
                "NormalizeLine collapses spurious CJK intra-word spaces");
            Check(LocalOcr.NormalizeLine("Windows 11  ABC  2026")=="Windows 11 ABC 2026",
                "NormalizeLine preserves normal English word spaces");
            Check(LocalOcr.NormalizeLine("16 ： 24 ： 57")=="16:24:57",
                "NormalizeLine repairs fullwidth timestamp colons and spaces");
            Check(LocalOcr.NormalizeLine("v 1 . 2 . 0  3 . 14  98 ％")=="v1.2.0 3.14 98%",
                "NormalizeLine repairs versions, decimals, and percentages");
            Check(LocalOcr.NormalizeLine("XZ3 - 化成整机 60 × 60 × 5")=="XZ3-化成整机 60×60×5",
                "NormalizeLine repairs hyphenated technical codes and dimensions");
            Check(LocalOcr.NormalizeLine("src / Ocr . cs  error _ code  2026 / 05 / 18")=="src/Ocr.cs error_code 2026/05/18",
                "NormalizeLine repairs file paths, identifiers, and dates");
            Check(LocalOcr.NormalizeLine("Error 404： 找不到文件")=="Error 404: 找不到文件",
                "NormalizeLine normalizes ASCII error colon before space");
            Check(LocalOcr.NormalizeLine("项目名称：XZ3-化成整机")=="项目名称：XZ3-化成整机",
                "NormalizeLine preserves Chinese fullwidth colon after CJK label");
            Check(LocalOcr.NormalizeLine("WEEKEND / 山野计划")=="WEEKEND / 山野计划",
                "NormalizeLine preserves spaced title separators");
            Check(LocalOcr.NormalizeLine("End. Next")=="End. Next",
                "NormalizeLine preserves sentence period spacing");
            Check(LocalOcr.NormalizeLine("0，25")=="0.25" && LocalOcr.NormalizeLine("0，1，2")=="0，1，2",
                "NormalizeLine repairs decimal zero-comma without breaking Chinese lists");

            // TextSwipe low-contrast sensitivity on both light and dark UI surfaces
            using(var lowLight=RenderOcrFixture(new[]{"上一行干扰","低对比度测试","下一行干扰"},
                "Microsoft YaHei UI",14,Color.FromArgb(238,241,245),Color.FromArgb(182,190,198),
                FontStyle.Regular,TextRenderingHint.AntiAliasGridFit,18,10,8))
            {
                var sel=TextSwipe.Select(lowLight,new Point(24,45),new Point(100,46),1f,PickMode.Smart);
                Check(sel.IsLine && sel.Recognize && sel.Bounds.Left<=18 && sel.Bounds.Right>=102 &&
                    sel.Bounds.Top>=26 && sel.Bounds.Bottom<=62,
                    "TextSwipe detects very low-contrast light UI row without clipping endpoints or neighbor bleed");
            }
            using(var lowDark=RenderOcrFixture(new[]{"其他项","版本号 v2.4.18","更新项"},
                "Microsoft YaHei UI",14,Color.FromArgb(32,41,53),Color.FromArgb(88,98,112),
                FontStyle.Regular,TextRenderingHint.AntiAliasGridFit,18,10,8))
            {
                var sel=TextSwipe.Select(lowDark,new Point(24,45),new Point(104,46),1f,PickMode.Smart);
                Check(sel.IsLine && sel.Recognize && sel.Bounds.Left<=18 && sel.Bounds.Right>=110 &&
                    sel.Bounds.Top>=26 && sel.Bounds.Bottom<=62,
                    "TextSwipe detects low-contrast dark UI row with breathing padding");
            }
            // Smooth gentle gradient blank area must still NOT falsely trigger line capture
            using(var grad=new Bitmap(240,80,Pixels.Format))
            {
                using(var g=Graphics.FromImage(grad))
                using(var br=new LinearGradientBrush(new Rectangle(0,0,240,80),Color.FromArgb(245,247,250),Color.FromArgb(228,234,242),0f))
                    g.FillRectangle(br,0,0,240,80);
                var blank=TextSwipe.Select(grad,new Point(30,40),new Point(180,41),1f,PickMode.Smart);
                Check(!blank.Recognize && !blank.IsLine,
                    "TextSwipe ignores smooth blank gradients without false positives");
            }
        }

        static void ExtendedOcrTests(string language)
        {
            // 1. Dark-mode UI mixed text (light text on dark surface)
            using(var bmp=RenderOcrFixture(new[]{"Error 404: 找不到文件 config.json"},
                "Microsoft YaHei UI",13,Color.FromArgb(30,30,30),Color.FromArgb(212,212,212)))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("Error 404:") && text.Contains("找不到文件") && text.Contains("config.json"),
                    "OCR reads dark-mode mixed CJK + English + filename accurately");
            }

            // 2. Low-contrast dark & light gray text
            using(var bmp=RenderOcrFixture(new[]{"版本号 v2.4.18"},
                "Microsoft YaHei UI",15,Color.FromArgb(34,43,54),Color.FromArgb(100,114,130)))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("版本号") && text.Contains("v2.4.18"),
                    "OCR reads faint dark-mode gray version text");
            }
            using(var bmp=RenderOcrFixture(new[]{"系统状态 正常运行"},
                "Microsoft YaHei UI",14,Color.FromArgb(27,34,44),Color.FromArgb(115,128,142)))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Replace(" ","").Trim();
                Check(text=="系统状态正常运行",
                    "OCR reads muted dark-mode CJK status text");
            }

            // 3. White / colored text on colored buttons and badges
            using(var bmp=RenderOcrFixture(new[]{"确认提交"},
                "Microsoft YaHei UI",14,Color.FromArgb(0,123,113),Color.White,FontStyle.Bold,
                TextRenderingHint.AntiAliasGridFit,14,7))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Replace(" ","").Trim();
                Check(text=="确认提交",
                    "OCR reads white text on teal button without losing edge characters");
            }
            using(var bmp=RenderOcrFixture(new[]{"导出 PDF 文档"},
                "Microsoft YaHei UI",13,Color.FromArgb(32,138,255),Color.White,FontStyle.Regular,
                TextRenderingHint.AntiAliasGridFit,14,7))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("导出") && text.Contains("PDF") && text.Contains("文档"),
                    "OCR reads white text on blue button");
            }
            using(var bmp=RenderOcrFixture(new[]{"团队日程 2026/05/12"},
                "Microsoft YaHei UI",13,Color.FromArgb(237,248,246),Color.FromArgb(0,123,113),FontStyle.Bold))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("团队日程") && text.Contains("2026/05/12"),
                    "OCR reads teal text on mint badge with date slashes intact");
            }
            using(var bmp=RenderOcrFixture(new[]{"划词截图 提取文字"},
                "Microsoft YaHei UI",13,Color.FromArgb(20,38,53),Color.FromArgb(53,229,194)))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Replace(" ","").Trim();
                Check(text=="划词截图提取文字",
                    "OCR reads cyan accent text on dark slate UI");
            }

            // 4. Technical / CAD spec with dimensions, decimals, and percentages
            using(var bmp=RenderOcrFixture(new[]{"方管 40×40×3.5mm 误差 0.25 比例 100%"},
                "Microsoft YaHei UI",13,Color.White,Color.Black))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("方管") && text.Contains("40×40×3.5mm") && text.Contains("0.25") && text.Contains("100%"),
                    "OCR reads CAD dimension, decimal, and percentage string accurately");
            }

            // 5. Tight dark crop (2px margin) must not inject phantom border '|'/'I' artifacts
            using(var bmp=RenderOcrFixture(new[]{"机架装配 XZ3-01"},
                "Microsoft YaHei UI",14,Color.FromArgb(42,58,76),Color.White,FontStyle.Regular,
                TextRenderingHint.AntiAliasGridFit,2,2))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("机架装配") && text.Contains("Z3") && text.Contains("01") && !text.StartsWith("|") && !text.EndsWith("|"),
                    "OCR reads tight dark crop without phantom border pipe artifacts");
            }

            // 6. Wide 1600x220 desktop strip with small 12px dark text (previously forced to 1x scale!)
            using(var bmp=RenderOcrFixture(new[]{"日志时间 16:24:57 状态 正常","模块名称 XZ3-化成整机 v1.2.0"},
                "Microsoft YaHei UI",12,Color.FromArgb(22,27,34),Color.FromArgb(230,237,243),
                FontStyle.Regular,TextRenderingHint.AntiAliasGridFit,12,8,6,1600,220))
            {
                string text=LocalOcr.ReadAsync(bmp,language).GetAwaiter().GetResult().Trim();
                var lines=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                Check(lines.Length==2 && text.Contains("16:24:57") && text.Contains("正常") &&
                    text.Contains("化成整机") && text.Contains("v1.2.0"),
                    "OCR upscales wide low-res desktop strip cleanly and preserves multi-line layout");
            }

            // 7. Real multi-background gradient + card fixture (Samples.Travel)
            using(var travel=Samples.Travel())
            {
                string text=LocalOcr.ReadAsync(travel,language).GetAwaiter().GetResult();
                Check(text.Contains("环湖骑行路线") && text.Contains("北岸码头") && text.Contains("落日观景台"),
                    "OCR preserves accuracy across mixed dark-gradient and light-card poster");
            }

            // 8. End-to-end TextSwipe + LocalOcr hard cases
            CaptureSelection sel;
            using(var crop=RenderSwipeFixture(new[]{"上一行干扰内容","自动保存于 09:18:07","下一行干扰内容"},1,
                "Microsoft YaHei UI",14,Color.FromArgb(238,241,245),Color.FromArgb(148,158,170),0.04f,0.96f,out sel))
            {
                Check(crop!=null && sel.IsLine,"low-contrast light swipe yields valid crop");
                string text=LocalOcr.ReadAsync(crop,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("自动保存于") && text.Contains("09:18:07") && !text.Contains("干扰"),
                    "end-to-end swipe OCR reads low-contrast light row cleanly");
            }
            using(var crop=RenderSwipeFixture(new[]{"其他设置项","版本号 v2.4.18","检查更新"},1,
                "Microsoft YaHei UI",14,Color.FromArgb(32,41,53),Color.FromArgb(108,120,136),0.05f,0.95f,out sel))
            {
                Check(crop!=null && sel.IsLine,"low-contrast dark swipe yields valid crop");
                string text=LocalOcr.ReadAsync(crop,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("版本号") && text.Contains("v2.4.18") && !text.Contains("更新"),
                    "end-to-end swipe OCR reads low-contrast dark row cleanly");
            }
            using(var crop=RenderSwipeFixture(new[]{"开始检测","版本 v1.2.0 16:24:57","全部完成"},1,
                "Microsoft YaHei UI",12,Color.FromArgb(22,30,44),Color.FromArgb(235,242,248),0.03f,0.97f,out sel))
            {
                Check(crop!=null && sel.IsLine,"small 12px dark swipe yields valid crop");
                string text=LocalOcr.ReadAsync(crop,language).GetAwaiter().GetResult().Trim();
                Check(text.Contains("版本") && text.Contains("v1.2.0") && text.Contains("16:24:57") && !text.Contains("完成"),
                    "end-to-end swipe OCR reads small 12px dark version + timestamp row cleanly");
            }
            using(var crop=RenderSwipeFixture(new[]{"确认提交"},0,
                "Microsoft YaHei UI",14,Color.FromArgb(0,123,113),Color.White,0.08f,0.92f,out sel))
            {
                Check(crop!=null && sel.IsLine,"white-on-teal button swipe yields valid crop");
                string text=LocalOcr.ReadAsync(crop,language).GetAwaiter().GetResult().Replace(" ","").Trim();
                Check(text=="确认提交",
                    "end-to-end swipe OCR reads white-on-teal button text cleanly");
            }
            using(var crop=RenderSwipeFixture(new[]{"标题行","1280x720","底部行"},1,
                "Microsoft YaHei UI",14,Color.White,Color.FromArgb(30,30,30),0.04f,0.96f,out sel))
            {
                Check(crop!=null && sel.IsLine,"narrow-stem swipe yields valid crop");
                string text=LocalOcr.ReadAsync(crop,language).GetAwaiter().GetResult().Trim();
                Check(OcrEditDistance(text.Replace("×","x"),"1280x720")==0,
                    "end-to-end swipe OCR keeps narrow first and last digits intact");
            }
        }
    }
}
