using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace ShiPing
{
    // Windows Graphics Capture and the D3D11 texture copy stay on the GPU.
    // The decoder/encoder may continue using a sample after the next capture frame has arrived.
    internal sealed class DesktopFrames : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
        [DllImport("d3d11.dll",ExactSpelling=true)]
        static extern int D3D11CreateDevice(IntPtr adapter,int driver,IntPtr software,uint flags,IntPtr levels,uint count,
            uint sdk,out IntPtr device,out uint level,out IntPtr context);
        [DllImport("d3d11.dll",ExactSpelling=true)] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr source,out IntPtr device);
        [DllImport("d3d11.dll",ExactSpelling=true)] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr source,out IntPtr surface);

        [ComImport,Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICaptureFactory
        {
            IntPtr CreateForWindow(IntPtr handle,[In] ref Guid id);
            IntPtr CreateForMonitor(IntPtr monitor,[In] ref Guid id);
        }
        [ComImport,Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDxgiAccess { IntPtr GetInterface([In] ref Guid id); }

        [StructLayout(LayoutKind.Sequential)]
        struct TextureDesc
        {
            public uint Width,Height,Mips,ArraySize,Format,SampleCount,SampleQuality,Usage,BindFlags,CpuFlags,MiscFlags;
        }
        // Slots from the Windows SDK ID3D11Device, ID3D11DeviceContext and ID3D11Multithread interfaces.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NewTexture(IntPtr d,ref TextureDesc desc,IntPtr init,out IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResource(IntPtr c,IntPtr target,IntPtr from);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Protect(IntPtr multithread,int value);
        static T Method<T>(IntPtr ptr,int index) where T:class
        {
            var address=Marshal.ReadIntPtr(Marshal.ReadIntPtr(ptr),index*IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
        }
        static IntPtr Query(IntPtr instance,string interfaceId)
        {
            var iid=new Guid(interfaceId);
            IntPtr value;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance,ref iid,out value));
            return value;
        }
        static T Wrap<T>(IntPtr ptr)
        {
            try{return (T)Marshal.GetObjectForIUnknown(ptr);}
            finally{Marshal.Release(ptr);}
        }
        IntPtr device,context,latest;
        IDirect3DDevice projected;
        NewTexture make;
        CopyResource copy;
        TextureDesc descriptor;
        GraphicsCaptureItem item;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;
        volatile bool closed;
        public int Width {get;private set;}
        public int Height {get;private set;}
        public static IntPtr Monitor(Point at){return MonitorFromPoint(at,2);}
        public DesktopFrames(IntPtr target,bool window)
        {
            try
            {
                if(target==IntPtr.Zero || !GraphicsCaptureSession.IsSupported())
                    throw new InvalidOperationException("此电脑暂不支持 Windows 图形捕获。请检查显卡驱动与系统录屏权限。");
                var factory=(ICaptureFactory)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
                var iid=new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
                item=Wrap<GraphicsCaptureItem>(window ? factory.CreateForWindow(target,ref iid) : factory.CreateForMonitor(target,ref iid));
                Width=item.Size.Width;Height=item.Size.Height;
                if(Width<2 || Height<2)throw new InvalidOperationException("当前显示区域不可用。");
                item.Closed+=Closed;
                CreateDevice();
                descriptor=new TextureDesc{Width=(uint)Width,Height=(uint)Height,Format=87,Mips=1,ArraySize=1,SampleCount=1,BindFlags=8|32};
                Marshal.ThrowExceptionForHR(make(device,ref descriptor,IntPtr.Zero,out latest));
                pool=Direct3D11CaptureFramePool.CreateFreeThreaded(projected,DirectXPixelFormat.B8G8R8A8UIntNormalized,3,item.Size);
                session=pool.CreateCaptureSession(item);
                session.IsCursorCaptureEnabled=true;
            }
            catch{Dispose();throw;}
        }
        void Closed(GraphicsCaptureItem sender,object args){closed=true;}
        void CreateDevice()
        {
            uint level;
            int hr=D3D11CreateDevice(IntPtr.Zero,1,IntPtr.Zero,0x20,IntPtr.Zero,0,7,out device,out level,out context);
            if(hr<0)hr=D3D11CreateDevice(IntPtr.Zero,5,IntPtr.Zero,0x20,IntPtr.Zero,0,7,out device,out level,out context);
            Marshal.ThrowExceptionForHR(hr);
            var protect=Query(context,"9B7E4E00-342C-4106-A19F-4F2704F689F0");
            try {Method<Protect>(protect,5)(protect,1);}
            finally {Marshal.Release(protect);}
            make=Method<NewTexture>(device,5);
            copy=Method<CopyResource>(context,47);
            var dxgi=Query(device,"54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            try
            {
                IntPtr p;
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out p));
                projected=Wrap<IDirect3DDevice>(p);
            }
            finally {Marshal.Release(dxgi);}
        }
        public void Start()
        {
            session.StartCapture();
            long deadline=RecordClock.Now+TimeSpan.TicksPerSecond*5;
            while(!Refresh())
            {
                if(RecordClock.Now>deadline)throw new TimeoutException("没有收到屏幕画面。请尝试窗口化或无边框游戏模式。");
                Thread.Sleep(5);
            }
        }
        bool Refresh()
        {
            if(closed)throw new InvalidOperationException("录制的显示器或窗口已关闭。");
            Direct3D11CaptureFrame newest=null;
            try
            {
                for(int i=0;i<3;i++)
                {
                    var next=pool.TryGetNextFrame();
                    if(next==null)break;
                    if(newest!=null)newest.Dispose();
                    newest=next;
                }
                if(newest==null)return false;
                if(newest.ContentSize.Width!=Width || newest.ContentSize.Height!=Height)
                    throw new InvalidOperationException("显示器分辨率发生变化，已结束本次录屏。");
                var iid=new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
                IntPtr frame=((IDxgiAccess)newest.Surface).GetInterface(ref iid);
                try{copy(context,latest,frame);}
                finally{Marshal.Release(frame);}
                return true;
            }
            finally{if(newest!=null)newest.Dispose();}
        }
        // A private snapshot also gives a static desktop a valid final video sample.
        public IDirect3DSurface Snapshot()
        {
            Refresh();
            IntPtr tex;
            Marshal.ThrowExceptionForHR(make(device,ref descriptor,IntPtr.Zero,out tex));
            try
            {
                copy(context,tex,latest);
                var dxgi=Query(tex,"CAFCB56C-6AC3-4889-BF47-9E23BBD260EC");
                try
                {
                    IntPtr surface;
                    Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi,out surface));
                    return Wrap<IDirect3DSurface>(surface);
                }
                finally{Marshal.Release(dxgi);}
            }
            finally{Marshal.Release(tex);}
        }
        public void Dispose()
        {
            if(item!=null){item.Closed-=Closed;item=null;}
            if(session!=null){session.Dispose();session=null;}
            if(pool!=null){pool.Dispose();pool=null;}
            if(latest!=IntPtr.Zero){Marshal.Release(latest);latest=IntPtr.Zero;}
            if(projected!=null){projected.Dispose();projected=null;}
            if(context!=IntPtr.Zero){Marshal.Release(context);context=IntPtr.Zero;}
            if(device!=IntPtr.Zero){Marshal.Release(device);device=IntPtr.Zero;}
        }
    }
    internal static class RecordClock
    {
        public static long Now
        {
            get
            {
                return (long)(System.Diagnostics.Stopwatch.GetTimestamp()*
                    (10000000.0/System.Diagnostics.Stopwatch.Frequency));
            }
        }
    }
}
