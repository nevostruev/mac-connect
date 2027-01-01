using MacConnect.HP;
using System.Net;
using System.Net.Sockets;

static class ControlTests
{
    internal static async Task Run()
    {
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using var client=new TcpClient();
        await client.ConnectAsync((IPEndPoint)server.LocalEndpoint);
        using var peer=await server.AcceptTcpClientAsync();
        using var entered=new ManualResetEventSlim();
        var stream=client.GetStream();
        byte[] message=[0,0,0,1,..new byte[8],0,0,4,81,0,10,0,5,4,176,3,32,9,96,6,64];
        byte[] Receive()
        {
            entered.Set();
            var record=new byte[message.Length];
            stream.ReadExactly(record);
            return record;
        }
        var worker=new ControlWorker(client.Client,Receive,_=>{},new AppleClipboard(),(_,_)=>{});
        try
        {
            peer.GetStream().Write(message,0,1);
            if(!entered.Wait(2000)) throw new Exception("Control worker did not start");
            for(int i=0;i<1000;i++)
                if(worker.TryLayout(out _)) throw new Exception("Partial layout");
            peer.GetStream().Write(message,1,message.Length-1);
            DisplayMode? layout=null;
            if(!SpinWait.SpinUntil(()=>worker.TryLayout(out layout),2000) || layout!=new DisplayMode(1200,800,2400,1600))
                throw new Exception("Missing layout");
            entered.Reset();
            peer.GetStream().WriteByte(0);
            if(!entered.Wait(2000)) throw new Exception("Missing partial read");
        }
        finally { await Task.Run(worker.Dispose).WaitAsync(TimeSpan.FromSeconds(3)); }
        Console.WriteLine("PASS: partial TCP control records leave layout polling responsive and cancel cleanly");
    }
}
