// Multiple producers, one socket writer. Never mutate a packet after dequeue.
internal sealed class InputQueue(int capacity=1024)
{
    internal readonly record struct Packet(byte[] Data,int WheelTicks,bool Motion);
    readonly LinkedList<Packet> pending=new();
    readonly SemaphoreSlim available=new(0);
    int buttons;
    bool closed;
    internal volatile bool Overloaded;

    internal bool Enqueue(byte[] data,int ticks=0)
    {
        lock(pending)
        {
            if(closed) return false;
            bool pointer=data[0]==5;
            bool motion=pointer && ticks==0 && data[1]==buttons && buttons<8;
            if(pointer) buttons=data[1]&7;
            var item=new Packet(data,ticks,motion);
            // Press, release, wheel, keyboard and control messages are barriers.
            if(motion && pending.Last is {} tail && tail.Value.Motion)
            {
                tail.Value=item;
                return true;
            }
            if(pending.Count==capacity)
            {
                // Sacrifice hover coordinates before any drag endpoint or key.
                var hover=pending.First;
                while(hover!=null && !(hover.Value.Motion && hover.Value.Data[1]==0))
                    hover=hover.Next;
                if(hover==null)
                {
                    if(motion && buttons==0) return true;
                    Overloaded=true;
                    Close();
                    return false;
                }
                pending.Remove(hover);
                pending.AddLast(item);
                return true; // The number of semaphore permits is unchanged.
            }
            pending.AddLast(item);
            available.Release();
            return true;
        }
    }

    internal async ValueTask<Packet?> ReadAsync()
    {
        await available.WaitAsync().ConfigureAwait(false);
        lock(pending)
        {
            if(closed) return null;
            var item=pending.First!.Value;
            pending.RemoveFirst();
            return item;
        }
    }

    internal void Close()
    {
        lock(pending)
        {
            if(closed) return;
            closed=true;
            pending.Clear();
            available.Release();
        }
    }
}
