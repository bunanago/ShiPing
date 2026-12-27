using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;

namespace ShiPing
{
    internal static partial class TestSuite
    {
        static void StorageTests()
        {
            string origin=Path.Combine(home,"library-1"),future=Path.Combine(home,"第二个资料库");
            var prefs=Preferences.Load(origin);
            var store=new HistoryStore(origin);
            var outbox=new Outbox(origin,store);
            Check(prefs.DataRoot==origin && store.Pictures==Path.Combine(origin,"截图") && store.Movies==Path.Combine(origin,"录屏"),
                "screenshots and recordings share a single root");
            Check(StorageLocation.Normalize(@"D:\")==@"D:\拾屏","drive root resolves to dedicated folder");
            Throws(()=>StorageLocation.Normalize(@"relative\path"),"relative or ambiguous drive path rejected");
            Throws(()=>StorageLocation.Validate(store,Path.Combine(store.Root,"nested")),"cannot put new library inside old history");
            foreach(string bad in new[]{@"..\other","nul","Aux.png",@"\.","x/y","a:b","CON.txt","COM1","a?","tail.",new string('z',73)})
                Throws(()=>PictureNames.Normalize(bad),"invalid image title "+bad.Substring(0,Math.Min(bad.Length,14)));
            Check(PictureNames.Normalize("  会议 第一次.png ")=="会议 第一次","strip pasted PNG extension and surrounding whitespace");
            var instant=new DateTime(2026,8,3,9,23,42,180,DateTimeKind.Utc);
            Shot one,two;
            using(var picture=Solid(300,200))
            {
                one=store.Create(picture,instant);two=store.Create(picture,instant.AddTicks(2));
                Check(one.Picture!=two.Picture && File.Exists(one.Picture) && File.Exists(two.Picture),"same millisecond names never collide");
                string old=one.Picture;
                var scene=store.Load(one);
                store.Rename(one,scene,"周末出行.png",picture);
                Check(one.Title=="周末出行" && !File.Exists(old) && File.Exists(one.Picture),"rename on disk and in history");
                string title=one.Title;
                Throws(()=>store.Rename(one,scene,"..\\escape",picture),"reject escaping rename");
                Check(one.Title==title && File.Exists(one.Picture),"rejected title keeps old file");
                var other=store.Load(two);
                store.Rename(two,other,title,picture);
                Check(two.FileLabel=="周末出行 (2)" && File.Exists(one.Picture),"duplicate manual name gets a suffix");
                store.Rename(two,other,"",picture);
                Check(two.FileLabel==PictureNames.Generated(two.When) && File.Exists(two.Picture),"blank input regenerates a timestamp");
                string changed=two.Picture;
                File.WriteAllText(changed,"external content");
                store.Rename(two,other,"",picture);
                Check(File.ReadAllText(changed)=="external content" && two.Picture!=changed,"keep an externally modified PNG");
                var batch=outbox.Prepare(new[]{new Choice(one,false)});
                Check(Path.GetFileName(batch[0]).Contains("周末出行"),"share uses custom name");
                Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(batch[0]),DateTime.UtcNow.AddDays(-2));
                outbox.Purge(false);Check(!File.Exists(batch[0]),"expire sharing cache for renamed screenshots");
                var redaction=Samples.Mark(Tool.Cover,0,0,72,56,3,"#000000");
                scene=scene.Next(redaction);
                store.OutputFiles.Background=true;
                for(int i=0;i<6;i++)
                {
                    var state=i%2==0?scene.Jump(-1):scene;
                    using(var b=Painter.Flatten(picture,state))store.Save(one,state,b);
                }
                store.OutputFiles.Flush();
                using(var b=Pixels.Load(one.Picture))Check(b.GetPixel(17,17).R==0,"background output ends on latest edited version");
                Check(store.Load(one).Label=="周末出行" && store.Load(one).CanUndo,"rename persists independently from undo steps");
            }
            var movie="拾屏_20260803_193236_441.mp4";
            File.WriteAllBytes(Path.Combine(store.Movies,movie),new byte[]{21,31,41,51});
            File.WriteAllText(Path.Combine(store.Movies,"personal.txt"),"not ours");
            File.WriteAllText(Path.Combine(one.Folder,"extra.txt"),"do not copy");
            StorageLocation.Validate(store,future);
            var cancelled=new CancellationToken(true);
            Throws(()=>StorageLocation.CopyLibrary(store,future,cancelled,null),"cancel before copying keeps source");
            StorageLocation.CopyLibrary(store,future,CancellationToken.None,null);
            Check(File.Exists(one.Picture) && File.Exists(Path.Combine(future,"截图",one.FileLabel+".png")),"relocation keeps original and new copies");
            Throws(()=>StorageLocation.CopyLibrary(store,future,CancellationToken.None,null),"refuse to overwrite destination records");
            prefs.SaveFolder=future;prefs.Save();
            store.SwitchTo(Preferences.Load(origin).DataRoot);
            var moved=store.Entries().Single(p=>p.Id==one.Id);
            Check(moved.Title==one.Title && store.Load(moved).CanUndo && PictureOutput.Owned(moved,moved.Picture),
                "moved library reopens with name, history and managed output");
            Check(File.Exists(Path.Combine(store.Movies,movie)) && !File.Exists(Path.Combine(store.Movies,"personal.txt")) &&
                !File.Exists(Path.Combine(moved.Folder,"extra.txt")),"copy only known library files and recordings");
            var next=outbox.Prepare(new[]{new Choice(moved,false)});
            Check(next[0].StartsWith(Path.Combine(future,"Outbox")),"new shares use updated storage location");
            using(var b=Pixels.Load(next[0]))Check(b.GetPixel(17,17).R==0,"redaction present after changing drives");
        }
        static void RecordingTests()
        {
            string path=Path.Combine(home,"record-preferences");
            var prefs=Preferences.Load(path);
            Check(prefs.RecordKey.Text=="Shift + W" && prefs.CaptureKey.Text=="Shift + Q","independent global shortcut defaults");
            Check(prefs.RecordSound && prefs.FrameRate==30,"system audio and 30 fps enabled by default");
            prefs.RecordKey=new Shortcut(3,'R');prefs.CaptureKey=Shortcut.Off;prefs.FrameRate=60;prefs.RecordSound=false;prefs.Save();
            var again=Preferences.Load(path);
            Check(again.RecordKey.Text=="Ctrl + Alt + R" && again.CaptureKey.Key==0 && !again.RecordSound && again.FrameRate==60,
                "custom recording shortcut, sound and frame rate persisted");
            Check(ScreenRecorder.MovieSize(2560,1440)==new Size(1920,1080),"downscale large display to 1080p");
            Check(ScreenRecorder.MovieSize(1440,2560)==new Size(1080,1920),"portrait screen preserves orientation");
            Check(ScreenRecorder.MovieSize(1680,1050)==new Size(1680,1050),"no unnecessary upscaling");
            var landscape=ScreenRecorder.MovieSize(3440,1440);
            Check(landscape.Width==1920 && landscape.Height%2==0 && Math.Abs(landscape.Width*1440.0/3440-landscape.Height)<1.1,
                "ultrawide output retains aspect ratio and even dimensions");
            Check(RecordBar.Time(TimeSpan.FromSeconds(68))=="01:08" && RecordBar.Time(TimeSpan.FromSeconds(3610))=="01:00:10",
                "elapsed time across hour boundary");
            Check(AudioTimeline.Frames(TimeSpan.TicksPerHour)==172800000,"audio time scale at one hour");
            var q=new AudioTimeline();
            q.Add(4,Enumerable.Range(1,24).Select(n=>(byte)n).ToArray());
            var a=q.Read(0,7);var b2=q.Read(7,5);
            Check(a.Length==28 && a[15]==0 && a[16]==1 && a[27]==12 && b2[0]==13 && b2[11]==24 && b2[12]==0,
                "split audio packet, leading silence and end padding");
            q.Add(2000,new byte[]{1,2,3,4});
            Check(q.Read(1500,480).All(v=>v==0) && q.Read(2000,1)[3]==4,"real silence between playback events preserved");
            var buffer=new AudioTimeline();
            buffer.Add(10,new byte[16]);buffer.Add(AudioTimeline.Rate*13,new byte[16]);
            Check(buffer.LostFrames==4,"bounded loopback buffer");
        }
    }
}
