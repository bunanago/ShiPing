using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using Windows.Storage;
using Forms=System.Windows.Forms;

namespace ShiPing
{
    internal static partial class TestSuite
    {
        // Only the synthetic fixture window is captured. Audio is opt-in via -LoopbackTest.
        // Output files stay in the suite's temporary directory and are removed on completion.
        static void VideoTest(bool sound)
        {
            Console.WriteLine(sound?"Testing video with default playback audio (loopback).":"Testing video without audio.");
            Exception error=null;
            using(var window=new Forms.Form{Text="拾屏 · 录屏测试",ClientSize=new Size(960,540),
                FormBorderStyle=Forms.FormBorderStyle.None,StartPosition=Forms.FormStartPosition.CenterScreen})
            using(var fixture=Samples.Travel())
            using(var timer=new Forms.Timer{Interval=20})
            {
                int x=0;
                window.BackgroundImage=fixture;window.BackgroundImageLayout=Forms.ImageLayout.Stretch;
                window.Paint+=delegate(object sender,Forms.PaintEventArgs e){
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    e.Graphics.FillEllipse(Brushes.Crimson,x,144,60,60);
                };
                timer.Tick+=delegate{x=(x+10)%900;window.Invalidate();};
                window.Shown+=async delegate{
                    timer.Start();
                    var recorder=new ScreenRecorder(window.Handle,true,Path.Combine(home,"录屏测试"),sound,60);
                    try
                    {
                        await Task.Delay(200);
                        var operation=recorder.RunAsync();
                        var deadline=DateTime.UtcNow.AddSeconds(12);
                        while(!operation.IsCompleted && !recorder.Started && DateTime.UtcNow<deadline)await Task.Delay(30);
                        if(recorder.Started && !operation.IsCompleted)await Task.Delay(3500);
                        recorder.Stop();recorder.Stop();
                        if(await Task.WhenAny(operation,Task.Delay(12000))!=operation)throw new TimeoutException("MP4 finalization stalled.");
                        var output=await operation;
                        Check(output.Frames>10 && File.Exists(output.Path) && new FileInfo(output.Path).Length>1024,"video frames encoded to MP4");
                        Check(sound?output.AudioFrames>0:output.AudioFrames==0,"audio stream respects preference");
                        Check(String.IsNullOrEmpty(output.Warning),"no driver or capture warnings");
                        var file=await WindowsTask.Await(StorageFile.GetFileFromPathAsync(output.Path));
                        var details=await WindowsTask.Await(file.Properties.GetVideoPropertiesAsync());
                        Check(details.Width==960 && details.Height==540,"Windows can read the saved video resolution");
                        Check(details.Duration.TotalSeconds>3 && Math.Abs((details.Duration-output.Elapsed).TotalSeconds)<0.25,"movie duration follows recording time");
                        if(sound)Check(Math.Abs(output.AudioFrames/(double)AudioTimeline.Rate-details.Duration.TotalSeconds)<0.25,
                            "audio and video durations match");
                        Console.WriteLine("  {0} captured frames in {1:0.00} s, output duration {2:0.00} s",
                            output.Frames,output.Elapsed.TotalSeconds,details.Duration.TotalSeconds);
                    }
                    catch(Exception ex){error=ex;}
                    finally{recorder.Stop();timer.Stop();window.Close();}
                };
                Forms.Application.Run(window);
            }
            if(error!=null)throw new InvalidOperationException("Live video test failed.",error);
        }
    }
}
