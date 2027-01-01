static class InputQueueTests
{
    internal static async Task Run()
    {
        static void Check(bool ok)
        {
            if(!ok) throw new Exception("Input queue ordering or overload");
        }
        var q=new InputQueue(6);
        void Move(byte mask,int x)=>Check(q.Enqueue([5,mask,(byte)(x>>8),(byte)x,0,0]));
        Move(1,5);
        for(int i=0;i<50000;i++) Move(1,i);
        Check(q.Enqueue([4,1]));
        Move(1,9);
        Move(0,10);
        Check(q.Enqueue([5,8],30));
        async Task Expect(byte[] data,int ticks=0)
        {
            var next=await q.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Check(next is {} item && item.Data.SequenceEqual(data) && item.WheelTicks==ticks);
        }
        await Expect([5,1,0,5,0,0]);
        await Expect([5,1,195,79,0,0]);
        await Expect([4,1]);
        await Expect([5,1,0,9,0,0]);
        await Expect([5,0,0,10,0,0]);
        await Expect([5,8],30);
        q=new InputQueue(2);
        Move(0,10);
        Check(q.Enqueue([4,1]) && q.Enqueue([4,0]));
        Move(0,11);
        await Expect([4,1]);
        await Expect([4,0]);
        var waiting=q.ReadAsync();
        Check(!waiting.IsCompleted);
        q.Close();
        Check(await waiting==null && !q.Overloaded);
        q=new InputQueue(1);
        Check(q.Enqueue([4,1]) && !q.Enqueue([4,0]) && q.Overloaded);
        Console.WriteLine("PASS: 50,000 drag moves, input barriers, hover eviction, overload and shutdown");
    }
}
