using RiscVSim.Core;

namespace RiscVSim.Tests;

/// <summary>Mini framework de testes (sem dependências externas, para rodar até sem acesso ao NuGet).</summary>
public sealed class TestFailure : Exception { public TestFailure(string m) : base(m) { } }

public static class T
{
    public static void True(bool cond, string msg) { if (!cond) throw new TestFailure(msg); }
    public static void Eq<V>(V expected, V actual, string what)
    {
        if (!EqualityComparer<V>.Default.Equals(expected, actual))
            throw new TestFailure($"{what}: esperado {Fmt(expected)}, obtido {Fmt(actual)}");
    }
    static string Fmt<V>(V v) => v is uint u ? $"0x{u:X8}" : v is int i ? i.ToString() : v?.ToString() ?? "null";

    public static Machine Run(string asm, bool pipeline = false, bool cache = false, bool zeroLatency = true,
                              long maxSteps = 2_000_000, Action<MachineConfig>? tweak = null, Action<Machine>? beforeRun = null)
    {
        var res = Assembler.Assemble(asm);
        if (!res.Ok) throw new TestFailure("erro de montagem: " + string.Join("; ", res.Errors));
        return RunImage(res.Image, pipeline, cache, zeroLatency, maxSteps, tweak, beforeRun);
    }

    public static Machine RunImage(byte[] image, bool pipeline = false, bool cache = false, bool zeroLatency = true,
                                   long maxSteps = 2_000_000, Action<MachineConfig>? tweak = null, Action<Machine>? beforeRun = null)
    {
        var cfg = new MachineConfig { Pipeline = pipeline, VramRefreshInterval = 0 };
        cfg.Cache.Enabled = cache;
        if (zeroLatency) { cfg.RamAccessPs = 0; cfg.RamBurstPs = 0; }
        tweak?.Invoke(cfg);
        var m = new Machine(cfg);
        m.Load(image);
        beforeRun?.Invoke(m);
        m.Run(maxSteps);
        return m;
    }

    public static uint Reg(Machine m, int r) => m.Cpu.Regs[r];
    public static uint Mem(Machine m, uint addr) => m.Ram.PeekWord(addr);
}
