using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

internal static class SingleInstance
{
    // The mutex arbitrates simultaneous starts, even from different EXE paths.
    // The window property identifies our HWND independently of its title.
    const string DefaultName="MacConnect.7f8fae90-45b6-43f0-88ad-306584bab90d";
    delegate bool VisitWindow(IntPtr hwnd,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(VisitWindow visit,IntPtr state);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr hwnd,string key,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd,string key);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

    public static void Run(Func<Window> create,string name=DefaultName)
    {
        var scope=new NamedWaitHandleOptions { CurrentUserOnly=true,CurrentSessionOnly=true };
        using var gate=new Mutex(false,name,scope);
        bool primary;
        try { primary=gate.WaitOne(0); }
        catch(AbandonedMutexException) { primary=true; }
        if(!primary)
        {
            // A second launch can arrive before the first window is visible.
            for(int i=0;i<100;i++)
            {
                IntPtr existing=IntPtr.Zero;
                EnumWindows((hwnd,_)=>{
                    if(GetProp(hwnd,name)==IntPtr.Zero || !IsWindowVisible(hwnd)) return true;
                    existing=hwnd;
                    return false;
                },IntPtr.Zero);
                if(existing!=IntPtr.Zero)
                {
                    if(IsIconic(existing))
                    {
                        ShowWindowAsync(existing,9); // SW_RESTORE preserves prior maximization
                        SpinWait.SpinUntil(()=>!IsIconic(existing),500);
                    }
                    SetForegroundWindow(existing);
                    return;
                }
                Thread.Sleep(40);
            }
            return;
        }
        try
        {
            var app=new Application();
            var window=create();
            window.SourceInitialized+=(_,_)=>SetProp(new WindowInteropHelper(window).Handle,name,new IntPtr(1));
            app.Run(window);
        }
        finally { gate.ReleaseMutex(); }
    }
}
