using System.IO;
using System.Runtime.InteropServices;

namespace MacConnect.HP;

// The decoder thread owns CUDA registration and draws into alternating surfaces.
internal sealed class GpuPresenter : IDisposable
{
    const string Cuda="nvcuda.dll", Native="MacConnect.Gpu.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Cuda)]
    static extern int cuMemcpyDtoD_v2(ulong dest,ulong src,nuint bytes);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Cuda)]
    static extern int cuGraphicsD3D11RegisterResource(out nint handle,nint buffer,uint flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Cuda)]
    static extern int cuGraphicsMapResources(uint count,ref nint handle,nint stream);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Cuda)]
    static extern int cuGraphicsResourceGetMappedPointer_v2(out ulong ptr,out nuint size,nint handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Cuda)]
    static extern int cuGraphicsUnmapResources(uint count,ref nint handle,nint stream);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Cuda)]
    static extern int cuGraphicsUnregisterResource(nint handle);
    const DllImportSearchPath Local=DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32;
    [DefaultDllImportSearchPaths(Local),DllImport(Native)]
    static extern int Create(int w,int h,int pitch,int full,out nint presenter,out nint buffer);
    [DefaultDllImportSearchPaths(Local),DllImport(Native)]
    static extern int Draw(nint presenter,int index,out nint surface);
    [DefaultDllImportSearchPaths(Local),DllImport(Native)]
    static extern int Destroy(nint presenter);
    nint presenter,handle;
    (int Width,int Height,int Pitch,bool Full) format;
    int next;

    static void Check(int status,[System.Runtime.CompilerServices.CallerArgumentExpression("status")] string? call=null)
    {
        if(status!=0) throw new InvalidOperationException($"{call} returned 0x{status:X8}");
    }

    // The caller must hand the surface to WPF before drawing another frame.
    internal nint Render(ulong source,int width,int height,int pitch,bool full)
    {
        if(pitch%4!=0) throw new InvalidDataException("Unsupported GPU row alignment.");
        if(presenter==0 || format!=(width,height,pitch,full))
        {
            Dispose();
            Check(Create(width,height,pitch,full?1:0,out presenter,out var buffer));
            Check(cuGraphicsD3D11RegisterResource(out handle,buffer,0));
            format=(width,height,pitch,full);
        }
        nuint length=checked((nuint)(pitch*height*3));
        Check(cuGraphicsMapResources(1,ref handle,0));
        try
        {
            Check(cuGraphicsResourceGetMappedPointer_v2(out var dst,out var size,handle));
            if(size<length) throw new InvalidDataException("Short GPU buffer.");
            Check(cuMemcpyDtoD_v2(dst,source,length));
        }
        finally { Check(cuGraphicsUnmapResources(1,ref handle,0)); }
        Check(Draw(presenter,next,out var surface));
        next=1-next;
        return surface;
    }

    public void Dispose()
    {
        if(handle!=0) cuGraphicsUnregisterResource(handle);
        if(presenter!=0) Destroy(presenter);
        handle=presenter=0;
    }
}
