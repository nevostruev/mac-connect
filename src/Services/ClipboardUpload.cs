using MacConnect.HP;
using System.Runtime.InteropServices;

// A rejected copy must still block paste after the background poll has seen it.
internal sealed class ClipboardUpload(Func<uint> sequence,Func<string> read)
{
    internal uint Sequence { get; private set; }=sequence();
    string? rejected;

    internal void AcceptRemote()
    {
        Sequence=sequence();
        rejected=null;
    }

    internal string? Flush(AppleClipboard board,Action<byte[]> send)
    {
        const string retry="Clipboard busy or changed. Try pasting again.";
        uint current=sequence();
        if(current==0) return retry;
        if(current==Sequence) return rejected;
        board.Pending=0;
        string text;
        try { text=read(); }
        catch(ExternalException) { return retry; }
        if(current!=sequence()) return retry;
        var packet=AppleClipboard.Pack(text);
        if(current!=sequence()) return retry;
        Sequence=current;
        rejected=null;
        if(packet==null)
            return rejected=text.Length==0 ? "Only plain text can be shared." : "Text cannot be shared. Copy a smaller selection.";
        send(packet);
        return null;
    }
}
