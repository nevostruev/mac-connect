using System.Diagnostics;
using System.Windows;

static class InstanceTests
{
    public static void Run(string[] args)
    {
        if(args.Length==2)
        {
            SingleInstance.Run(()=>throw new InvalidOperationException("Duplicate window"),args[1]);
            return;
        }
        var name="MacConnect.Test."+Guid.NewGuid().ToString("N");
        var thread=new Thread(()=>SingleInstance.Run(()=>{
            var window=new Window { Width=240,Height=100,Title="Mac Connect activation test",
                ShowInTaskbar=false,ShowActivated=false,Opacity=0 };
            window.Loaded+=async (_,_)=>{
                try
                {
                    foreach(var state in new[]{WindowState.Normal,WindowState.Maximized})
                    {
                        window.WindowState=state;
                        window.WindowState=WindowState.Minimized;
                        await Task.Delay(150);
                        using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){
                            UseShellExecute=false,CreateNoWindow=true,ArgumentList={"--single-instance",name}
                        })!;
                        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                        await Task.Delay(200);
                        if(child.ExitCode!=0 || window.WindowState!=state)
                            throw new InvalidOperationException($"Expected {state}, got {window.WindowState}");
                        Console.WriteLine($"PASS: second process restored {state} window");
                    }
                }
                finally { window.Close(); }
            };
            return window;
        },name));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }
}
