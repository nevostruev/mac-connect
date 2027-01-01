using System.IO;
using System.Runtime.InteropServices;

namespace MacConnect.HP;

// Windows x64 ABI, NVIDIA Video Codec SDK. No SDK files are redistributed.
// Create, feed, and dispose on the same thread that owns the CUDA context.

internal sealed class NvDecoder : IDisposable
{
    const string Driver="nvcuda.dll", Video="nvcuvid.dll";
    delegate int Callback(IntPtr user,IntPtr argument);
    [StructLayout(LayoutKind.Explicit,Size=136)]
    struct Parser
    {
        [FieldOffset(0)] public int Codec;
        [FieldOffset(4)] public int Surfaces;
        [FieldOffset(8)] public int Clock;
        [FieldOffset(48)] public IntPtr Sequence;
        [FieldOffset(56)] public IntPtr Decode;
        [FieldOffset(64)] public IntPtr Display;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Packet
    {
        public int Flags,Size;
        public IntPtr Pointer;
        public long Timestamp;
    }
    [StructLayout(LayoutKind.Explicit,Size=128)]
    struct Decoder
    {
        [FieldOffset(0)] public int Width;
        [FieldOffset(4)] public int Height;
        [FieldOffset(8)] public int Surfaces;
        [FieldOffset(12)] public int Codec;
        [FieldOffset(16)] public int Chroma;
        [FieldOffset(20)] public int Flags;
        [FieldOffset(48)] public short Right;
        [FieldOffset(50)] public short Bottom;
        [FieldOffset(52)] public int Output;
        [FieldOffset(60)] public int TargetWidth;
        [FieldOffset(64)] public int TargetHeight;
        [FieldOffset(68)] public int Outputs;
    }
    [StructLayout(LayoutKind.Explicit,Size=272)]
    struct Processing
    {
        [FieldOffset(0)] public int Progressive;
        [FieldOffset(12)] public int Unpaired;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Driver)] static extern int cuInit(uint flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Driver)] static extern int cuCtxCreate_v2(out IntPtr context,uint flags,int device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Driver)] static extern int cuCtxDestroy_v2(IntPtr context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Driver)] static extern int cuMemcpyDtoH_v2(IntPtr cpu,ulong gpu,nuint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidCreateVideoParser(out IntPtr parser,ref Parser options);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidParseVideoData(IntPtr parser,ref Packet packet);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidDestroyVideoParser(IntPtr parser);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidCreateDecoder(out IntPtr decoder,ref Decoder options);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidDestroyDecoder(IntPtr decoder);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidDecodePicture(IntPtr decoder,IntPtr picture);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidMapVideoFrame64(IntPtr decoder,int picture,out ulong frame,out int pitch,ref Processing options);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Video)] static extern int cuvidUnmapVideoFrame64(IntPtr decoder,ulong frame);

    readonly Callback sequence,decode,display;
    readonly Func<int,int,FrameBuffer> prepare;
    readonly Action<bool> presented;
    readonly GpuPresenter gpuPresenter;
    IntPtr context,parser,decoder;
    Exception? failure;
    int width,height;
    bool full;
    int[] pixels=[];
    byte[] planes=[];
    public string Format {get;private set;}="Waiting for HEVC";

    static void Check(int result,string stage)
    {
        if(result!=0) throw new IOException($"NVIDIA {stage} failed ({result}).");
    }

    public NvDecoder(Func<int,int,FrameBuffer> prepare,Action<bool> presented,RendererChoice renderer)
    {
        this.prepare=prepare;
        this.presented=presented;
        gpuPresenter=new(renderer);
        sequence=(_,p)=>Guard(()=>Configure(p));
        decode=(_,p)=>Guard(()=>{ Check(cuvidDecodePicture(decoder,p),"HEVC decode"); return 1; });
        display=(_,p)=>Guard(()=>{ if(p!=IntPtr.Zero) Show(Marshal.ReadInt32(p)); return 1; });
        try
        {
            Check(cuInit(0),"driver");
            Check(cuCtxCreate_v2(out context,4,0),"context");
            var options=new Parser {Codec=8,Surfaces=1,Clock=90000,
                Sequence=Marshal.GetFunctionPointerForDelegate(sequence),
                Decode=Marshal.GetFunctionPointerForDelegate(decode),
                Display=Marshal.GetFunctionPointerForDelegate(display)};
            Check(cuvidCreateVideoParser(out parser,ref options),"parser");
        }
        catch { Dispose(); throw; }
    }

    int Guard(Func<int> work)
    {
        if(failure!=null) return 0;
        try { return work(); }
        catch(Exception ex) { failure=ex; return 0; }
    }

    int Configure(IntPtr format)
    {
        int codedWidth=Marshal.ReadInt32(format,16),codedHeight=Marshal.ReadInt32(format,20);
        int chroma=Marshal.ReadInt32(format,40);
        int bits=8+Marshal.ReadByte(format,13);
        int surfaces=Math.Max(4,(int)Marshal.ReadByte(format,15));
        int w=Marshal.ReadInt32(format,32),h=Marshal.ReadInt32(format,36);
        full=(Marshal.ReadByte(format,56)&8)!=0;
        Format=$"HEVC {codedWidth}x{codedHeight} visible {w}x{h} chroma {chroma} depth {bits} full {full}";
        if(chroma!=3 || bits!=8 || w<1 || h<1 || w>codedWidth || h>codedHeight ||
           codedWidth>8192 || codedHeight>8192 || (long)codedWidth*codedHeight>16777216 ||
           surfaces>24 || Marshal.ReadInt64(format,24)!=0)
            throw new IOException("Unsupported NVIDIA format: "+Format);
        if(decoder!=IntPtr.Zero) { Check(cuvidDestroyDecoder(decoder),"reset"); decoder=IntPtr.Zero; }
        var info=new Decoder { Width=codedWidth,Height=codedHeight,Codec=8,Chroma=3,Flags=4,
            Right=(short)w,Bottom=(short)h,Output=2,TargetWidth=w,TargetHeight=h,Outputs=2,Surfaces=surfaces };
        Check(cuvidCreateDecoder(out decoder,ref info),"4:4:4 decoder");
        width=w; height=h;
        pixels=[];
        planes=[];
        return surfaces;
    }

    void Show(int index)
    {
        var frame=prepare(width,height);
        var settings=new Processing{Progressive=1,Unpaired=1};
        Check(cuvidMapVideoFrame64(decoder,index,out ulong gpu,out int pitch,ref settings),"map");
        bool native=false;
        try
        {
            if(pitch<width || pitch>16384) throw new InvalidDataException("Invalid video pitch.");
            native=gpuPresenter.TryPresent(gpu,width,height,pitch,full);
            if(!native) Download(gpu,pitch);
        }
        finally { cuvidUnmapVideoFrame64(decoder,gpu); }
        if(!native) frame.PublishVideo(pixels);
        presented(native);
    }

    void Download(ulong gpu,int pitch)
    {
        if(pixels.Length!=width*height) pixels=new int[width*height];
        int size=checked(3*pitch*height);
        if(planes.Length!=size) planes=new byte[size];
        var handle=GCHandle.Alloc(planes,GCHandleType.Pinned);
        try { Check(cuMemcpyDtoH_v2(handle.AddrOfPinnedObject(),gpu,(nuint)size),"download"); }
        finally { handle.Free(); }
        ConvertPixels(planes,pixels,width,height,pitch,full);
    }

    internal static void ConvertPixels(byte[] data,int[] pixels,int width,int height,int pitch,bool full)
    {
        int plane=pitch*height;
        int yScale=full?256:298,offset=full?0:16;
        int rv=full?403:459,gu=full?48:55,gv=full?120:136,bu=full?475:541;
        Parallel.For(0,height,y=>{
            int src=y*pitch,dst=y*width;
            for(int x=0;x<width;x++,src++)
            {
                int l=(data[src]-offset)*yScale+128,u=data[src+plane]-128,v=data[src+2*plane]-128;
                int red=Math.Clamp((l+rv*v)>>8,0,255),green=Math.Clamp((l-gu*u-gv*v)>>8,0,255);
                int blue=Math.Clamp((l+bu*u)>>8,0,255);
                pixels[dst+x]=(red<<16)|(green<<8)|blue;
            }
        });
    }

    public void Feed(byte[] bytes,int size,long timestamp)
    {
        var handle=GCHandle.Alloc(bytes,GCHandleType.Pinned);
        try
        {
            var packet=new Packet{Flags=2|8,Pointer=handle.AddrOfPinnedObject(),Size=size,Timestamp=timestamp};
            int status=cuvidParseVideoData(parser,ref packet);
            if(failure!=null) throw new IOException(failure.Message,failure);
            Check(status,"parse");
        }
        finally { handle.Free(); GC.KeepAlive(this); }
    }

    public void Dispose()
    {
        gpuPresenter.Dispose();
        if(parser!=IntPtr.Zero) cuvidDestroyVideoParser(parser);
        if(decoder!=IntPtr.Zero) cuvidDestroyDecoder(decoder);
        if(context!=IntPtr.Zero) cuCtxDestroy_v2(context);
        parser=decoder=context=IntPtr.Zero;
        GC.KeepAlive(this);
    }
}
