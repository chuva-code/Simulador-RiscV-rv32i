namespace RiscVSim.Core;

public sealed class RegisterFile
{
    readonly uint[] r = new uint[32];
    public uint this[int i] => r[i];
    /// <summary>x0 é fixo em zero.</summary>
    public void Write(int i, uint v) { if (i != 0) r[i] = v; }
    public uint[] Snapshot() => (uint[])r.Clone();
    public void Reset() { Array.Clear(r); r[2] = MemoryMap.StackTop; }

    public static readonly string[] AbiNames =
    {
        "zero","ra","sp","gp","tp","t0","t1","t2","s0","s1","a0","a1","a2","a3","a4","a5","a6","a7",
        "s2","s3","s4","s5","s6","s7","s8","s9","s10","s11","t3","t4","t5","t6"
    };
}
