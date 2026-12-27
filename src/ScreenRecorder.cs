using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ShiPing
{
    internal sealed class RecordingResult
    {
        public string Path;
        public string Warning;
        public int Frames;
        public long AudioFrames;
        public TimeSpan Elapsed;
    }

    // One session, two streams, one monotonic clock. Samples are requested by the Windows encoder.
    internal sealed class ScreenRecorder
    {
        const long Second=TimeSpan.TicksPerSecond;
        readonly IntPtr target;
        readonly bool window,withSound;
        readonly int rate;
        readonly string folder;
        readonly object videoGate=new object(), audioGate=new object();
        long startTime,stopTime;
        DesktopFrames desktop;
        Loopback audio;
        long nextVideo,nextAudio;
        int captured;
        Exception captureFailure;
        string warning;
        long lastSpaceCheck;
        public ScreenRecorder(IntPtr target,bool window,string folder,bool sound,int frameRate)
        {
            this.target=target;this.window=window;this.folder=Path.GetFullPath(folder);withSound=sound;
            rate=frameRate==60?60:30;
        }
        public bool Started {get{return Interlocked.Read(ref startTime)>0;}}
        public bool Stopping {get{return Interlocked.Read(ref stopTime)!=0;}}
        public bool HasSound {get{return withSound;}}
        public bool SoundAvailable {get{var a=audio;return a!=null && a.Available;}}
        public TimeSpan Elapsed
        {
            get
            {
                long start=Interlocked.Read(ref startTime),end=Interlocked.Read(ref stopTime);
                return start==0?TimeSpan.Zero:TimeSpan.FromTicks(Math.Max(0,(end==0?RecordClock.Now:end)-start));
            }
        }
        public void Stop(){Interlocked.CompareExchange(ref stopTime,RecordClock.Now,0);}
        public static System.Drawing.Size MovieSize(int w,int h)
        {
            if(w<2 || h<2)throw new ArgumentException("录制区域太小。");
            double factor=Math.Min(1,Math.Min(1920.0/Math.Max(w,h),1080.0/Math.Min(w,h)));
            return new System.Drawing.Size(Math.Max(2,(int)Math.Round(w*factor/2)*2),Math.Max(2,(int)Math.Round(h*factor/2)*2));
        }
        MediaEncodingProfile Profile()
        {
            var size=MovieSize(desktop.Width,desktop.Height);
            var profile=new MediaEncodingProfile();
            profile.Container.Subtype="MPEG4";
            uint bits=(uint)Math.Min(20000000,Math.Max(2500000,size.Width*size.Height*(rate==60?8:5)));
            profile.Video.Subtype="H264";
            profile.Video.Width=(uint)size.Width;profile.Video.Height=(uint)size.Height;profile.Video.Bitrate=bits;
            SetRate(profile.Video);
            profile.Audio=withSound?AudioEncodingProperties.CreateAac(AudioTimeline.Rate,2,160000):null;
            return profile;
        }
        void SetRate(VideoEncodingProperties properties)
        {
            properties.FrameRate.Numerator=(uint)rate;properties.FrameRate.Denominator=1;
            properties.PixelAspectRatio.Numerator=1;properties.PixelAspectRatio.Denominator=1;
        }
        MediaStreamSource CreateSource()
        {
            var format=VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8,(uint)desktop.Width,(uint)desktop.Height);
            // Input frames carry their own presentation timestamps. Specify the
            // output frame rate only, so the transform accepts variable-rate input.
            var video=new VideoStreamDescriptor(format);
            var source=withSound ? new MediaStreamSource(video,new AudioStreamDescriptor(
                AudioEncodingProperties.CreatePcm(AudioTimeline.Rate,2,16))) : new MediaStreamSource(video);
            source.BufferTime=TimeSpan.Zero;
            source.CanSeek=false;
            source.Starting+=Starting;
            source.SampleRequested+=Requested;
            return source;
        }
        void Starting(MediaStreamSource sender,MediaStreamSourceStartingEventArgs args)
        {
            Interlocked.CompareExchange(ref startTime,RecordClock.Now,0);
            args.Request.SetActualStartPosition(TimeSpan.Zero);
        }
        static bool LowSpace(string path)
        {
            var root=Path.GetPathRoot(path);
            if(String.IsNullOrEmpty(root) || root.StartsWith(@"\\",StringComparison.Ordinal)) return false;
            return new DriveInfo(root).AvailableFreeSpace<128L*1024*1024;
        }
        void Requested(MediaStreamSource sender,MediaStreamSourceSampleRequestedEventArgs args)
        {
            var request=args.Request;
            // Audio arrives in blocks. Complete it asynchronously so its 20 ms cadence
            // cannot block the following 16.7 ms video deadline in a 60 fps session.
            if(request.StreamDescriptor is AudioStreamDescriptor)
            {
                var deferral=request.GetDeferral();
                Task.Run(()=>{
                    try{Produce(request);}
                    finally
                    {
                        try{deferral.Complete();}
                        catch(Exception ex){Interlocked.CompareExchange(ref captureFailure,ex,null);Stop();}
                    }
                });
                return;
            }
            Produce(request);
        }
        void Produce(MediaStreamSourceSampleRequest request)
        {
            try
            {
                if(request.StreamDescriptor is VideoStreamDescriptor)
                {
                    lock(videoGate)request.Sample=Video();
                }
                else
                {
                    lock(audioGate)request.Sample=Audio();
                }
            }
            catch(Exception ex)
            {
                Interlocked.CompareExchange(ref captureFailure,ex,null);
                Stop();
                try{request.Sample=null;}catch(Exception){}
            }
        }
        // The capture clock never depends on the number of encoded frames. If encoding falls
        // behind, skip stale video frames instead of slowing the movie or drifting out of sync.
        void WaitFor(long timestamp)
        {
            while(!Stopping)
            {
                long wait=timestamp-RecordClock.Now;
                if(wait<=0)break;
                Thread.Sleep((int)Math.Min(15,Math.Max(1,wait/10000)));
            }
        }
        MediaStreamSample Video()
        {
            long start=Interlocked.Read(ref startTime);
            long when=nextVideo*Second/rate;
            WaitFor(start+when);
            long end=Interlocked.Read(ref stopTime);
            if(end>0 && captured!=0)return null;
            long now=RecordClock.Now;
            if(now-lastSpaceCheck>2*Second)
            {
                lastSpaceCheck=now;
                if(LowSpace(folder)){warning="磁盘剩余空间不足，已结束录屏。";Stop();}
            }
            long at=(now-start)*rate/Second;
            if(captured!=0 && at>nextVideo+1)nextVideo=at;
            when=nextVideo*Second/rate;
            using(var image=desktop.Snapshot())
            {
                var sample=MediaStreamSample.CreateFromDirect3D11Surface(image,TimeSpan.FromTicks(when));
                nextVideo++;captured++;
                sample.Duration=TimeSpan.FromTicks(nextVideo*Second/rate-when);
                return sample;
            }
        }
        MediaStreamSample Audio()
        {
            if(audio==null)return null;
            const int block=960;
            long start=Interlocked.Read(ref startTime);
            long when=nextAudio*Second/AudioTimeline.Rate;
            WaitFor(start+when+650000);
            long end=Interlocked.Read(ref stopTime);
            int count=block;
            if(end!=0)
            {
                long remaining=Math.Max(block,AudioTimeline.Frames(end-start))-nextAudio;
                if(remaining<=0)return null;
                count=(int)Math.Min(remaining,count);
            }
            var bytes=audio.Samples.Read(AudioTimeline.Frames(start)+nextAudio,count);
            using(var writer=new DataWriter())
            {
                writer.WriteBytes(bytes);
                var sample=MediaStreamSample.CreateFromBuffer(writer.DetachBuffer(),TimeSpan.FromTicks(when));
                nextAudio+=count;sample.Duration=TimeSpan.FromTicks(nextAudio*Second/AudioTimeline.Rate-when);
                return sample;
            }
        }
        static Task Complete(IAsyncActionWithProgress<double> action)
        {
            var pending=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            action.Completed=(op,status)=>{
                try{op.GetResults();pending.TrySetResult(true);}
                catch(Exception ex){pending.TrySetException(ex);}
                finally{try{op.Close();}catch(Exception){}}
            };
            return pending.Task;
        }
        async Task Encode(IRandomAccessStream output)
        {
            using(desktop=new DesktopFrames(target,window))
            using(audio=withSound?new Loopback():null)
            {
                var source=CreateSource();
                try
                {
                    var encoder=new MediaTranscoder{HardwareAccelerationEnabled=true};
                    PrepareTranscodeResult ready=null;
                    try{ready=await WindowsTask.Await(encoder.PrepareMediaStreamSourceTranscodeAsync(source,output,Profile())).ConfigureAwait(false);}
                    catch(Exception){/* Some hardware transforms fail during media-type negotiation. */}
                    if(ready==null || !ready.CanTranscode)
                    {
                        encoder.HardwareAccelerationEnabled=false;
                        ready=await WindowsTask.Await(encoder.PrepareMediaStreamSourceTranscodeAsync(source,output,Profile())).ConfigureAwait(false);
                    }
                    if(!ready.CanTranscode)
                        throw new InvalidOperationException("当前系统无法编码 H.264 视频，请检查 Windows 媒体组件。"+ready.FailureReason);
                    desktop.Start();
                    await Complete(ready.TranscodeAsync()).ConfigureAwait(false);
                    Stop();
                    if(audio!=null && (audio.Interrupted || audio.Samples.LostFrames>0))
                        warning="录制过程中播放设备或音频缓冲中断，部分片段可能没有声音。";
                    if(captureFailure!=null)
                    {
                        if(captured==0)throw captureFailure;
                        warning=captureFailure.Message;
                    }
                    if(captured==0)throw new IOException("未能写入画面，请重新录制。");
                }
                finally
                {
                    Stop();
                    source.Starting-=Starting;source.SampleRequested-=Requested;
                }
            }
        }
        public Task<RecordingResult> RunAsync()
        {
            return Task.Run(async ()=>{
                Directory.CreateDirectory(folder);
                if(LowSpace(folder))throw new IOException("保存盘空间不足 128 MB，请先释放空间或更换保存位置。");
                string name="拾屏_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff",System.Globalization.CultureInfo.InvariantCulture);
                string pending=Path.Combine(folder,".recording-"+Guid.NewGuid().ToString("N")+".mp4");
                using(File.Open(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                try
                {
                    var file=await WindowsTask.Await(StorageFile.GetFileFromPathAsync(pending)).ConfigureAwait(false);
                    using(var output=await WindowsTask.Await(file.OpenAsync(FileAccessMode.ReadWrite)).ConfigureAwait(false))
                        await Encode(output).ConfigureAwait(false);
                    if(new FileInfo(pending).Length<256)throw new IOException("录屏文件不完整。");
                    string final=Path.Combine(folder,name+".mp4");
                    for(int i=2;File.Exists(final);i++)final=Path.Combine(folder,name+" ("+i+").mp4");
                    File.Move(pending,final);
                    return new RecordingResult{Path=final,Frames=captured,AudioFrames=nextAudio,Elapsed=Elapsed,Warning=warning};
                }
                catch
                {
                    // Leave a non-empty partial file for recovery after an encoder or disk failure.
                    try{if(File.Exists(pending) && new FileInfo(pending).Length<256)File.Delete(pending);}catch(Exception){}
                    throw;
                }
            });
        }
    }
}
