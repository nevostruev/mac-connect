using MacConnect.HP;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

// All state changes run on the UI dispatcher, including Windows clipboard access.
internal sealed class ClipboardSync
{
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    readonly DispatcherTimer timer;
    readonly Action<string> notice;
    uint requestId;
    ClipboardUpload? upload;
    HighPerformanceSession? owner;

    internal ClipboardSync(Dispatcher dispatcher,Action<string> notice)
    {
        this.notice=notice;
        timer=new DispatcherTimer(DispatcherPriority.Background,dispatcher){Interval=TimeSpan.FromMilliseconds(150)};
        timer.Tick+=(_,_)=>Flush(false);
    }

    internal void Start(HighPerformanceSession session)
    {
        if(owner==session) return;
        Stop();
        owner=session;
        var current=upload=new ClipboardUpload(GetClipboardSequenceNumber,Clipboard.GetText);
        var board=session.Pasteboard;
        // A new subscription has a new upload even when the session is reused.
        board.Changed=()=>timer.Dispatcher.InvokeAsync(()=>{
            if(upload!=current || current.Sequence!=GetClipboardSequenceNumber()) return;
            if(++requestId==0) requestId=1;
            board.Pending=requestId;
            session.SendClipboard(AppleClipboard.Request(requestId));
        });
        board.Received=(id,text)=>timer.Dispatcher.InvokeAsync(()=>{
            if(upload!=current || board.Pending!=id || current.Sequence!=GetClipboardSequenceNumber()) return;
            board.Pending=0;
            try
            {
                // Preserve local rich formats when the server echoes our text.
                if(Clipboard.GetText()!=text) Clipboard.SetText(text);
                current.AcceptRemote();
            }
            catch(ExternalException) { notice("Windows clipboard busy. Copy again."); }
        });
        session.SendClipboard(AppleClipboard.Subscribe(true));
        timer.Start();
    }

    internal bool PreparePaste()=>Flush(true);

    bool Flush(bool paste)
    {
        if(owner==null || upload==null) return true;
        var error=upload.Flush(owner.Pasteboard,owner.SendClipboard);
        if(error!=null && paste) notice(error);
        return error==null;
    }

    internal void Stop(bool unsubscribe=false)
    {
        timer.Stop();
        upload=null;
        if(owner==null) return;
        owner.Pasteboard.Pending=0;
        owner.Pasteboard.Changed=null;
        owner.Pasteboard.Received=null;
        if(unsubscribe) owner.SendClipboard(AppleClipboard.Subscribe(false));
        owner=null;
    }
}
