using MacConnect.HP;
using static System.Buffers.Binary.BinaryPrimitives;

static class ClipboardTests
{
    internal static void Run()
    {
        static void Check(bool ok)
        {
            if(!ok) throw new Exception("Apple clipboard test failed");
        }
        var board=new AppleClipboard();
        int changes=0;
        var texts=new List<string>();
        board.Changed=()=>changes++;
        board.Received=(id,text)=>texts.Add(text);
        Check(AppleClipboard.Subscribe(true) is [21,0,0,1,0,0,0,0]);
        Check(AppleClipboard.Subscribe(false) is [21,0,0,2,0,0,0,0]);
        Check(AppleClipboard.Request(0x01020304) is [11,0,0,0,1,2,3,4]);
        byte[] notices=[20,0,0,4,0,1,0,4,20,0,0,6,0,1,0,2,0,0];
        foreach(byte b in notices) Check(board.Consume([b]).IsEmpty);
        Check(changes==1);
        // Complete zlib stream for one UTF-8 flavor, independent of Pack.
        byte[] hello=[31,0,0,0,0,0,0,1,0,0,0,47,0,0,0,46,
            120,156,99,96,96,96,100,96,96,16,43,40,77,202,201,76,214,43,45,73,179,
            208,45,200,73,204,204,211,45,73,173,40,97,64,0,214,140,212,156,156,124,0,249,124,10,152];
        Check(board.Consume(hello).IsEmpty && texts.Count==0);
        board.Pending=1;
        Check(board.Consume([..hello,0,0,0,1]) is [0,0,0,1] && texts is ["hello"]);
        var packet=AppleClipboard.Pack("Привет 🌎\r\nline")!;
        Check(packet[0]==31 && packet[^4..] is [0,0,255,255]);
        WriteUInt32BigEndian(packet.AsSpan(4),2);
        board.Consume(packet);
        Check(texts.Count==1);
        board.Pending=2;
        foreach(byte b in packet) board.Consume([b]);
        Check(texts is ["hello","Привет 🌎\r\nline"]);
        packet[16]=0;
        board.Consume(packet);
        WriteInt32BigEndian(packet.AsSpan(8),int.MaxValue);
        board.Consume(packet);
        Check(texts.Count==2 && AppleClipboard.Pack(new string('a',4194304))==null);
        uint sequence=1;
        string local="existing";
        bool busy=false,changed=false;
        int sent=0;
        var upload=new ClipboardUpload(()=>sequence,()=>{
            if(busy) throw new System.Runtime.InteropServices.COMException();
            if(changed) sequence++;
            return local;
        });
        bool CanPaste()=>upload.Flush(board,_=>sent++)==null;
        Check(CanPaste() && sent==0);
        sequence++;
        busy=true;
        Check(!CanPaste());
        busy=false;
        changed=true;
        Check(!CanPaste());
        changed=false;
        local=new string('a',4194304);
        Check(!CanPaste() && !CanPaste() && sent==0);
        sequence++;
        local="new";
        Check(CanPaste() && CanPaste() && sent==1);
        sequence++;
        local="";
        Check(!CanPaste());
        upload.AcceptRemote();
        Check(CanPaste() && sent==1);
        Console.WriteLine("PASS: clipboard paste gating, retries, rejected copies and recovery");
        Console.WriteLine("PASS: Apple clipboard notifications, fragments, Unicode, stale IDs and malformed data");
    }
}
