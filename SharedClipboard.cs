using MacConnect.HP;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

public partial class MainWindow
{
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    readonly DispatcherTimer clipboardTimer=new(){Interval=TimeSpan.FromMilliseconds(150)};
    uint clipboardSequence,requestId;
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
        clipboardSequence=GetClipboardSequenceNumber();
        var board=owner.Pasteboard;
        board.Changed=()=>Dispatcher.InvokeAsync(()=>{
            if(sharing!=owner || clipboardSequence!=GetClipboardSequenceNumber()) return;
            if(++requestId==0) requestId=1;
            board.Pending=requestId;
            owner.SendClipboard(AppleClipboard.Request(requestId));
        });
        board.Received=(id,text)=>Dispatcher.InvokeAsync(()=>{
            if(sharing!=owner || board.Pending!=id || clipboardSequence!=GetClipboardSequenceNumber()) return;
            board.Pending=0;
            try
            {
                // Preserve local rich formats when the server echoes our text.
                if(Clipboard.GetText()!=text) Clipboard.SetText(text);
                clipboardSequence=GetClipboardSequenceNumber();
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

    void SendLocalClipboard()
    {
        if(sharing==null || sharing!=session) return;
        uint sequence=GetClipboardSequenceNumber();
        if(sequence==clipboardSequence || sequence==0) return;
        sharing.Pasteboard.Pending=0;
        try
        {
            string text=Clipboard.GetText();
            if(sequence!=GetClipboardSequenceNumber()) return;
            clipboardSequence=sequence;
            if(text.Length==0) return;
            if(AppleClipboard.Pack(text) is {} packet) sharing.SendClipboard(packet);
            else ClipboardNotice("Text too large to share. Copy a smaller selection.");
        }
        catch(ExternalException) { } // Retry on the next tick.
    }

    void StopClipboard()
    {
        clipboardTimer.Stop();
        if(sharing==null) return;
        sharing.Pasteboard.Pending=0;
        sharing.Pasteboard.Changed=null;
        sharing.Pasteboard.Received=null;
        sharing=null;
    }
}
