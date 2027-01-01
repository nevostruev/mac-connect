using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// RFC 7798 single-picture packetization. No decoding-order fields.
internal sealed class HevcPackets(Action<byte[],int,long> feed)
{
    readonly MemoryStream picture=new();
    uint stamp;
    bool fragment,damaged,waiting=true,randomAccess;
    long last=-1;
    public int Lost {get;private set;}
    public bool Waiting=>waiting;
    public void Reset()
    {
        picture.SetLength(0);
        fragment=randomAccess=false;
    }
    void Start(int kind)
    {
        if(kind is >=16 and <=21) randomAccess=true;
        picture.Write([0,0,0,1]);
    }

    public void Add(ReadOnlySpan<byte> data,long seq,uint timestamp,bool end)
    {
        if(seq<=last) return;
        if(timestamp!=stamp)
        {
            if(picture.Length>0){ Lost++; waiting=true; }
            Reset();
            damaged=false;
            stamp=timestamp;
        }
        if(last>=0 && last+1!=seq)
        {
            Lost++;
            waiting=true;
            damaged=true;
        }
        last=seq;
        if(damaged) return;
        if(data.Length<3 || picture.Length>8*1024*1024) throw new InvalidDataException("Invalid HEVC packet.");
        int type=data[0]>>1&63;
        if(type==48)
        {
            data=data[2..];
            while(data.Length>0)
            {
                if(data.Length<4) throw new InvalidDataException("Truncated HEVC aggregation.");
                int size=ReadUInt16BigEndian(data);
                if(size<2 || size>data.Length-2) throw new InvalidDataException("Expected single-picture HEVC.");
                Start(data[2]>>1&63);
                picture.Write(data.Slice(2,size));
                data=data[(2+size)..];
            }
        }
        else if(type==49)
        {
            if((data[2]&128)!=0)
            {
                int kind=data[2]&63;
                Start(kind);
                picture.WriteByte((byte)((data[0]&129)|(kind<<1)));
                picture.WriteByte(data[1]);
                fragment=true;
            }
            if(!fragment) { damaged=waiting=true;Lost++;return; }
            picture.Write(data[3..]);
            fragment=(data[2]&64)==0;
        }
        else if(type<48)
        {
            Start(type);
            picture.Write(data);
        }
        else return;
        if(!end || fragment) return;
        if(randomAccess) waiting=false;
        if(!waiting) feed(picture.GetBuffer(),(int)picture.Length,timestamp);
        Reset();
    }
}
