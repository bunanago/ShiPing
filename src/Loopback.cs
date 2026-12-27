using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace ShiPing
{
    // Each frame is a stereo pair of signed 16-bit samples. Times are on the same
    // performance-counter clock as the video. Gaps between sounds are real silence.
    internal sealed class AudioTimeline
    {
        public const int Rate=48000;
        public const int Block=4;
        sealed class Packet
        {
            public long Begin;
            public byte[] Data;
            public long End {get{return Begin+Data.Length/Block;}}
        }
        readonly Queue<Packet> packets=new Queue<Packet>();
        long previous=-1;
        public long LostFrames {get;private set;}
        public static long Frames(long ticks){return (long)Math.Round(ticks*(Rate/10000000.0));}
        public void Add(long first,byte[] samples)
        {
            lock(packets)
            {
                // Small jitter in an audio driver timestamp must not introduce clicks.
                if(previous>=0 && Math.Abs(first-previous)<Rate/80)first=previous;
                var packet=new Packet{Begin=first,Data=samples};
                previous=packet.End;
                while(packets.Count>0 && packets.Peek().End<previous-Rate*12)
                {
                    LostFrames+=packets.Dequeue().Data.Length/Block;
                }
                packets.Enqueue(packet);
            }
        }
        public byte[] Read(long from,int count)
        {
            byte[] result=new byte[count*Block];
            long end=from+count;
            lock(packets)
            {
                while(packets.Count!=0)
                {
                    var p=packets.Peek();
                    if(p.Begin>=end)break;
                    long a=Math.Max(from,p.Begin), b=Math.Min(end,p.End);
                    if(b>a)Buffer.BlockCopy(p.Data,(int)(a-p.Begin)*Block,result,(int)(a-from)*Block,(int)(b-a)*Block);
                    if(p.End>end)break;
                    packets.Dequeue();
                }
            }
            return result;
        }
    }

    // WASAPI shared-mode loopback for the default playback endpoint. This code
    // never opens a microphone, changes user volume or injects audio into playback.
    internal sealed class Loopback : IDisposable
    {
        [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class EndpointFactory {}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEndpoints
        {
            void EnumAudioEndpoints(int flow,uint mask,out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow,int role,out IEndpoint device);
        }
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEndpoint
        {
            void Activate([In] ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.Interface)]out IClient client);
            void OpenPropertyStore(uint mode,out IntPtr store);
            void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
        }
        [StructLayout(LayoutKind.Sequential,Pack=2)]
        struct Wave
        {
            public ushort Format,Channels;
            public uint Rate,Bytes;
            public ushort Align,Bits,Extra;
        }
        [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            void Initialize(int mode,uint flags,long duration,long periodicity,[In] ref Wave format,IntPtr session);
            void GetBufferSize(out uint frames);
            void GetStreamLatency(out long latency);
            void GetCurrentPadding(out uint frames);
            void IsFormatSupported(int mode,IntPtr format,out IntPtr closest);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long normal,out long minimum);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr handle);
            void GetService([In] ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IPackets service);
        }
        [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPackets
        {
            void GetBuffer(out IntPtr buffer,out uint frames,out uint flags,out ulong devicePosition,out ulong clock);
            void ReleaseBuffer(uint frames);
            void GetNextPacketSize(out uint frames);
        }
        readonly Thread reader;
        readonly ManualResetEvent exit=new ManualResetEvent(false);
        readonly ManualResetEvent opened=new ManualResetEvent(false);
        readonly AudioTimeline timeline=new AudioTimeline();
        public AudioTimeline Samples{get{return timeline;}}
        public volatile bool Available;
        public volatile bool Interrupted;
        Exception initialError;
        IEndpoints endpoints;
        IClient client;
        IPackets packets;
        string current;
        bool disposed;
        public Loopback()
        {
            reader=new Thread(ReadPackets){Name="拾屏 · 系统声音",IsBackground=true,Priority=ThreadPriority.AboveNormal};
            reader.SetApartmentState(ApartmentState.MTA);
            reader.Start();
            bool ready=opened.WaitOne(6000);
            if(!ready || initialError!=null)
            {
                Dispose();
                throw new InvalidOperationException("无法录制系统声音。请确认默认播放设备可用，或在设置中关闭系统声音后录制。",initialError);
            }
        }
        void Connect()
        {
            IEndpoint device=null;
            try
            {
                endpoints.GetDefaultAudioEndpoint(0,0,out device);
                string id;device.GetId(out id);
                if(id==current && client!=null)return;
                Disconnect();
                var cls=typeof(IClient).GUID;
                device.Activate(ref cls,23,IntPtr.Zero,out client);
                var format=new Wave{Format=1,Channels=2,Rate=AudioTimeline.Rate,Bytes=AudioTimeline.Rate*4,Align=4,Bits=16};
                // Let the shared engine mix surround devices and resample to AAC-friendly 48 kHz.
                const uint Loop=0x20000,ConvertPcm=0x80000000,Quality=0x08000000;
                client.Initialize(0,Loop|ConvertPcm|Quality,2000000,0,ref format,IntPtr.Zero);
                var service=typeof(IPackets).GUID;
                client.GetService(ref service,out packets);
                client.Start();current=id;Available=true;
            }
            finally{if(device!=null)Marshal.ReleaseComObject(device);}
        }
        void Disconnect()
        {
            Available=false;current=null;
            if(client!=null)try{client.Stop();}catch(COMException){}
            if(packets!=null){Marshal.ReleaseComObject(packets);packets=null;}
            if(client!=null){Marshal.ReleaseComObject(client);client=null;}
        }
        void Pump()
        {
            uint frames;packets.GetNextPacketSize(out frames);
            for(int i=0;frames>0 && i<128;i++)
            {
                IntPtr source;uint flags;ulong position,qpc;
                packets.GetBuffer(out source,out frames,out flags,out position,out qpc);
                try
                {
                    if(frames!=0)
                    {
                        var data=new byte[checked((int)frames*AudioTimeline.Block)];
                        if((flags&2)==0 && source!=IntPtr.Zero)Marshal.Copy(source,data,0,data.Length);
                        long now=RecordClock.Now;
                        long timestamp=(long)qpc;
                        if((flags&4)!=0 || timestamp<=0 || Math.Abs(timestamp-now)>TimeSpan.TicksPerSecond*2)
                            timestamp=now-(long)frames*TimeSpan.TicksPerSecond/AudioTimeline.Rate;
                        timeline.Add(AudioTimeline.Frames(timestamp),data);
                    }
                }
                finally{packets.ReleaseBuffer(frames);}
                packets.GetNextPacketSize(out frames);
            }
        }
        void ReadPackets()
        {
            try
            {
                endpoints=(IEndpoints)new EndpointFactory();
                Connect();opened.Set();
                long check=RecordClock.Now+TimeSpan.TicksPerSecond;
                while(!exit.WaitOne(5))
                {
                    try
                    {
                        if(RecordClock.Now>=check || packets==null)
                        {
                            Connect();check=RecordClock.Now+TimeSpan.TicksPerSecond;
                        }
                        Pump();
                    }
                    catch(COMException)
                    {
                        Interrupted=true;Disconnect();
                        if(exit.WaitOne(400))break;
                    }
                }
            }
            catch(Exception ex){Interrupted=true;initialError=ex;}
            finally
            {
                opened.Set();Disconnect();
                if(endpoints!=null)Marshal.ReleaseComObject(endpoints);
            }
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;exit.Set();
            if(reader.Join(1800)){exit.Dispose();opened.Dispose();}
        }
    }
}
