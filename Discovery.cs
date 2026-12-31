using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

internal sealed record Computer(string Name, string Host, int Port, string ServiceHost="")
{
    public override string ToString() => $"{Name}   ·   {Host}   ·   {Port}";
}

internal static class Discovery
{
    const string Service = "_rfb._tcp.local";
    const ushort Ptr=12, Srv=33, A=1;
    static readonly IPEndPoint Group=new(IPAddress.Parse("224.0.0.251"),5353);
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    internal record Answer(string Name, ushort Type, string Value, int Port=0);

    internal static byte[] Question(string name, ushort type)
    {
        List<byte> bytes=[0,0,0,0,0,1,0,0,0,0,0,0];
        var labels=name.Split('.');
        if(type==Srv) labels=[name[..^(Service.Length+1)],..Service.Split('.')];
        foreach(var label in labels)
        {
            var data=Encoding.UTF8.GetBytes(label);
            if(data.Length is 0 or >63) throw new InvalidDataException();
            bytes.Add((byte)data.Length);
            bytes.AddRange(data);
        }
        bytes.AddRange([0,0,(byte)type,0,1]);
        return bytes.ToArray();
    }

    // Read compressed names with bounded jumps and label lengths.
    static string Name(byte[] data,ref int pos)
    {
        int cursor=pos, resume=-1;
        var result=new StringBuilder();
        for(int i=0;i<128 && cursor<data.Length;i++)
        {
            int n=data[cursor++];
            if(n==0)
            {
                pos=resume<0 ? cursor : resume;
                return result.ToString();
            }
            if(n>=192 && cursor<data.Length)
            {
                int target=((n&63)<<8)|data[cursor++];
                if(target>=cursor-2) throw new InvalidDataException();
                if(resume<0) resume=cursor;
                cursor=target;
                continue;
            }
            if(n>63 || cursor+n>data.Length || result.Length+n>254) throw new InvalidDataException();
            if(result.Length>0) result.Append('.');
            result.Append(Encoding.UTF8.GetString(data,cursor,n));
            cursor+=n;
        }
        throw new InvalidDataException();
    }

    internal static List<Answer> Parse(byte[] data)
    {
        List<Answer> result=[];
        if(data.Length<12 || (data[2]&128)==0) return result;
        int pos=4;
        int Word()
        {
            if(pos+2>data.Length) throw new InvalidDataException();
            pos+=2;
            return ReadUInt16BigEndian(data.AsSpan(pos-2));
        }
        int questions=Word(), count=Word()+Word()+Word();
        if(questions>64 || count>512) throw new InvalidDataException();
        for(int i=0;i<questions;i++) { Name(data,ref pos); pos+=4; }
        for(int i=0;i<count;i++)
        {
            string owner=Name(data,ref pos);
            int type=Word(), cls=Word(), high=Word(), low=Word(), size=Word();
            int end=pos+size;
            if(end>data.Length) throw new InvalidDataException();
            if((cls&32767)==1 && (high|low)!=0)
            {
                if(type==Ptr && Names.Equals(owner,Service))
                    result.Add(new(owner,Ptr,Name(data,ref pos)));
                if(type==Srv && size>=7)
                {
                    pos+=4;
                    int port=Word();
                    result.Add(new(owner,Srv,Name(data,ref pos),port));
                }
                if(type==A && size==4)
                    result.Add(new(owner,A,new IPAddress(data.AsSpan(pos,4)).ToString()));
            }
            if(pos>end) throw new InvalidDataException();
            pos=end;
        }
        return result;
    }

    internal static IEnumerable<Computer> Resolve(IEnumerable<Answer> records)
    {
        foreach(var ptr in records.Where(r=>r.Type==Ptr && r.Value.EndsWith("."+Service,StringComparison.OrdinalIgnoreCase)))
        {
            var srv=records.FirstOrDefault(r=>r.Type==Srv && Names.Equals(r.Name,ptr.Value) && r.Port>0);
            if(srv==null || !srv.Value.EndsWith(".local",StringComparison.OrdinalIgnoreCase)) continue;
            var address=records.FirstOrDefault(r=>r.Type==A && Names.Equals(r.Name,srv.Value));
            yield return new(ptr.Value[..^(Service.Length+1)],address?.Value??srv.Value,srv.Port,srv.Value);
        }
    }

    static async Task<List<Computer>> Browse(IPAddress local)
    {
        // An ephemeral source port asks Bonjour responders for unicast replies.
        using var udp=new UdpClient(new IPEndPoint(local,0));
        udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,local.GetAddressBytes());
        using var timeout=new CancellationTokenSource(3200);
        HashSet<Answer> records=[];
        HashSet<string> asked=new(Names);
        async Task Send(string name,ushort type) =>
            await udp.SendAsync(Question(name,type),Group,timeout.Token);
        try
        {
            for(int round=0;round<2;round++)
            {
                await Send(Service,Ptr);
                using var window=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                window.CancelAfter(1500);
                try
                {
                    while(records.Count<512)
                    {
                        var packet=await udp.ReceiveAsync(window.Token);
                        if(packet.RemoteEndPoint.Port!=5353) continue;
                        try
                        {
                            records.UnionWith(Parse(packet.Buffer));
                            foreach(var ptr in records.Where(r=>r.Type==Ptr && r.Value.EndsWith("."+Service,StringComparison.OrdinalIgnoreCase)))
                            {
                                var srv=records.FirstOrDefault(r=>r.Type==Srv && Names.Equals(r.Name,ptr.Value));
                                if(asked.Count>=64) break;
                                if(srv==null && asked.Add(ptr.Value)) await Send(ptr.Value,Srv);
                                if(srv!=null && srv.Value.EndsWith(".local",StringComparison.OrdinalIgnoreCase)
                                   && !records.Any(r=>r.Type==A && Names.Equals(r.Name,srv.Value)) && asked.Add(srv.Value))
                                    await Send(srv.Value,A);
                            }
                        }
                        catch(InvalidDataException) { /* Ignore malformed multicast replies. */ }
                    }
                }
                catch(OperationCanceledException) when(window.IsCancellationRequested) {}
            }
        }
        catch(OperationCanceledException) when(timeout.IsCancellationRequested) {}
        return Resolve(records).ToList();
    }

    public static async Task<List<Computer>> Find()
    {
        var tasks=NetworkInterface.GetAllNetworkInterfaces()
            .Where(n=>n.OperationalStatus==OperationalStatus.Up && n.SupportsMulticast && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
            .Select(u=>u.Address).Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork)
            .Distinct().Select(Browse).ToArray();
        if(tasks.Length==0) throw new IOException("No active IPv4 multicast adapter.");
        try { await Task.WhenAll(tasks); }
        catch(SocketException) when(tasks.Any(t=>t.IsCompletedSuccessfully)) {}
        return tasks.Where(t=>t.IsCompletedSuccessfully).SelectMany(t=>t.Result)
            .Distinct().OrderBy(c=>c.Name,Names).ToList();
    }
}

