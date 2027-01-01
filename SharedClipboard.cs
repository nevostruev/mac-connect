using MacConnect.HP;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

public partial class MainWindow
{
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    readonly DispatcherTimer clipboardTimer=new(){Interval=TimeSpan.FromMilliseconds(150)};
    uint requestId;
    ClipboardUpload? upload;
    Session? sharing;

    void ToggleClipboard(object sender,RoutedEventArgs e)
    {
        if(session is not {HighPerformance:true} owner) return;
        SavePreference(ClipboardKey,SharedClipboard.IsChecked ? 1 : 0);
        if(SharedClipboard.IsChecked) StartClipboard(owner);
        else
        {
            StopClipboard();
            owner.SendClipboard(AppleClipboard.Subscribe(false));
        }
    }

    void StartClipboard(Session owner)
    {
        sharing=owner;
        upload=new(GetClipboardSequenceNumber,Clipboard.GetText);
        var board=owner.Pasteboard;
        board.Changed=()=>Dispatcher.InvokeAsync(()=>{
            if(sharing!=owner || upload?.Sequence!=GetClipboardSequenceNumber()) return;
            if(++requestId==0) requestId=1;
            board.Pending=requestId;
            owner.SendClipboard(AppleClipboard.Request(requestId));
        });
        board.Received=(id,text)=>Dispatcher.InvokeAsync(()=>{
            if(sharing!=owner || board.Pending!=id || upload?.Sequence!=GetClipboardSequenceNumber()) return;
            board.Pending=0;
            try
            {
                // Preserve local rich formats when the server echoes our text.
                if(Clipboard.GetText()!=text) Clipboard.SetText(text);
                upload.AcceptRemote();
            }
            catch(ExternalException) { ClipboardNotice("Windows clipboard busy. Copy again."); }
        });
        owner.SendClipboard(AppleClipboard.Subscribe(true));
        clipboardTimer.Start();
    }

    void ClipboardNotice(string message)
    {
        noticeAge=0;
        ResizeResult.Text=message;
    }

    bool SendLocalClipboard(bool paste=false)
    {
        if(sharing==null || sharing!=session || upload==null) return true;
        var error=upload.Flush(sharing.Pasteboard,sharing.SendClipboard);
        if(error!=null && paste) ClipboardNotice(error);
        return error==null;
    }

    void StopClipboard()
    {
        clipboardTimer.Stop();
        upload=null;
        if(sharing==null) return;
        sharing.Pasteboard.Pending=0;
        sharing.Pasteboard.Changed=null;
        sharing.Pasteboard.Received=null;
        sharing=null;
    }
}
