using System.Runtime.InteropServices;

namespace LarpManager;

// Read-only projection of AMD's ADLX 1.0 C interfaces (ISystem.h, IPerformanceMonitoring.h).
// Slots below are relative to the named ADLX interface, not to IUnknown.
internal sealed unsafe class RadeonSensors : IDisposable
{
    const ulong Sdk1 = (1UL << 48) | (5UL << 16) | 30, Sdk2 = (2UL << 48) | 125;
    [DllImport("amdadlx64.dll", ExactSpelling=true, CallingConvention=CallingConvention.Cdecl)]
    static extern int ADLXQueryFullVersion(out ulong version);
    [DllImport("amdadlx64.dll", ExactSpelling=true, CallingConvention=CallingConvention.Cdecl)]
    static extern int ADLXInitialize(ulong version, out nint system);
    [DllImport("amdadlx64.dll", ExactSpelling=true, CallingConvention=CallingConvention.Cdecl)]
    static extern int ADLXTerminate();

    static readonly object gate = new();
    static nint system;
    static int users;
    static bool ownsRuntime;
    readonly List<Card> cards = new();
    nint performance;
    bool connected;

    sealed record Card(nint Gpu, string Name, uint MemoryMB, bool BoardWatts, bool ChipWatts, bool Temp, bool Usage, bool Vram);
    static nint Method(nint self,int index) => (*(nint**)self)[index];
    static void Release(nint obj) { if(obj!=0) ((delegate* unmanaged[Stdcall]<nint,int>)Method(obj,1))(obj); }
    static bool Query(nint self,int slot,out nint value)
    {
        nint result=0;
        int status=((delegate* unmanaged[Stdcall]<nint,nint*,int>)Method(self,slot))(self,&result);
        value=status==0?result:0;return value!=0;
    }
    static bool QueryGpu(nint self,int slot,nint gpu,out nint value)
    {
        nint result=0;
        int status=((delegate* unmanaged[Stdcall]<nint,nint,nint*,int>)Method(self,slot))(self,gpu,&result);
        value=status==0?result:0;return value!=0;
    }
    static bool Supported(nint caps,int slot)
    {
        byte value=0;
        return ((delegate* unmanaged[Stdcall]<nint,byte*,int>)Method(caps,slot))(caps,&value)==0 && value!=0;
    }
    public RadeonSensors()
    {
        try
        {
            lock(gate)
            {
                if(users==0)
                {
                    if(ADLXQueryFullVersion(out var version)!=0 || (version>>48) is not (1 or 2))return;
                    int status=ADLXInitialize(Math.Min(version,(version>>48)==2?Sdk2:Sdk1),out system);
                    if(status is not (0 or 2) || system==0)return;
                    ownsRuntime=status==0;
                }
                users++;connected=true;
            }
            if(!Query(system,9,out performance) || !Query(system,1,out var list))return;
            try
            {
                uint size=((delegate* unmanaged[Stdcall]<nint,uint>)Method(list,3))(list);
                uint first=((delegate* unmanaged[Stdcall]<nint,uint>)Method(list,5))(list);
                var at=(delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Method(list,11);
                for(uint i=0;i<Math.Min(size,64u);i++)
                {
                    nint gpu=0;
                    if(at(list,first+i,&gpu)!=0 || gpu==0)continue;
                    try
                    {
                        if(!QueryGpu(performance,21,gpu,out var caps))continue;
                        try
                        {
                            string name=Query(gpu,7,out var ptr)?Marshal.PtrToStringUTF8(ptr)??"AMD Radeon":"AMD Radeon";
                            uint total=0;
                            if(((delegate* unmanaged[Stdcall]<nint,uint*,int>)Method(gpu,11))(gpu,&total)!=0)total=0;
                            cards.Add(new(gpu,name,total,Supported(caps,9),Supported(caps,8),Supported(caps,6),Supported(caps,3),Supported(caps,11)));
                            gpu=0; // the card owns the list's acquired reference
                        }
                        finally { Release(caps); }
                    }
                    finally { Release(gpu); }
                }
            }
            finally { Release(list); }
        }
        catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { Dispose(); }
    }
    static double? Sensor(nint sample,int slot,bool supported)
    {
        if(!supported)return null;
        double value=0;
        return ((delegate* unmanaged[Stdcall]<nint,double*,int>)Method(sample,slot))(sample,&value)==0 &&
            double.IsFinite(value) && value>=0 ? value : null;
    }
    static string Value(double? n,string unit) => (n?.ToString("0")??"—")+unit;
    public void Read(List<string> lines)
    {
        foreach(var card in cards)
        {
            lines.Add(card.Name);
            if(!QueryGpu(performance,18,card.Gpu,out var sample)){lines.Add("GPU  暂无驱动读数");continue;}
            try
            {
                var board=Sensor(sample,10,card.BoardWatts);
                var power=board??Sensor(sample,9,card.ChipWatts);
                var load=Sensor(sample,4,card.Usage);
                string kind=board.HasValue?"整卡":power.HasValue?"芯片":"GPU";
                lines.Add(kind+"  "+Value(power," W")+"   "+Value(Sensor(sample,7,card.Temp)," °C")+"   "+Value(load is <=100?load:null,"%"));
                int used=0;
                if(card.Vram && ((delegate* unmanaged[Stdcall]<nint,int*,int>)Method(sample,12))(sample,&used)==0 && used>=0)
                    lines.Add(card.MemoryMB>0?$"显存  {used/1024d:F1} / {card.MemoryMB/1024d:F1} GiB":$"显存  {used/1024d:F1} GiB");
                else lines.Add("显存  暂无读数");
            }
            finally { Release(sample); }
        }
    }
    public void Dispose()
    {
        foreach(var card in cards)Release(card.Gpu);
        cards.Clear();Release(performance);performance=0;
        lock(gate)
        {
            if(!connected)return;
            connected=false;
            if(--users==0)
            {
                if(ownsRuntime)ADLXTerminate();
                system=0;ownsRuntime=false;
            }
        }
    }
}
