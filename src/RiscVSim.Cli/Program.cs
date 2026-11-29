using System.Diagnostics;
using RiscVSim.Core;

namespace RiscVSim.Cli;

static class Program
{
    const string Usage = @"Simulador RISC-V (RV32I + LDINC) - Grupo 5

Uso:
  riscvsim run   <programa.asm|.hex|.bin> [opções]   executa o programa
  riscvsim bench <programa.asm|.hex|.bin> [opções]   compara ciclo único x pipeline, com e sem cache
  riscvsim dis   <programa.asm|.hex|.bin>            lista o código de máquina desmontado

Opções:
  --pipeline            usa o processador com pipeline de 5 estágios
  --no-cache            desliga a cache
  --ways N              vias por conjunto (1 = mapeamento direto; padrão 4; 256 linhas no total)
  --policy lru|fifo     política de substituição (padrão lru)
  --block N             bytes por bloco da cache (padrão 16)
  --vram-interval N     mostra a VRAM a cada N instruções (padrão 1000)
  --max-steps N         limite de passos (padrão 50000000)
  --trace               imprime cada instrução executada (só ciclo único)
  --regs                mostra os registradores ao final
  --live                redesenha a VRAM no mesmo lugar (terminal ANSI)
  --quiet               só mostra a VRAM final
  --keys                lê o teclado do terminal (tecla 'I' dispara a interrupção)
  --key-at N:C          injeta a tecla C depois de N instruções (pode repetir)
  --trigger C           tecla que dispara a interrupção (padrão I)";

    sealed class Options
    {
        public string Cmd = "", File = "";
        public bool Pipeline, NoCache, Trace, Regs, Live, Quiet, Keys;
        public int Ways = 4, Block = 16, VramInterval = 1000;
        public ReplacementPolicy Policy = ReplacementPolicy.Lru;
        public long MaxSteps = 50_000_000;
        public char Trigger = 'I';
        public List<(long at, char key)> KeyAt = new();
    }

    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception e) when (e is ArgumentException or FormatException or FileNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine($"Erro: {e.Message}");
            return 2;
        }
    }

    static int Run(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine(Usage); return 1; }
        var o = new Options { Cmd = args[0], File = args[1] };
        for (int i = 2; i < args.Length; i++)
        {
            string NextArg() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} precisa de um valor");
            switch (args[i])
            {
                case "--pipeline": o.Pipeline = true; break;
                case "--no-cache": o.NoCache = true; break;
                case "--ways": o.Ways = int.Parse(NextArg()); break;
                case "--block": o.Block = int.Parse(NextArg()); break;
                case "--policy": o.Policy = NextArg().ToLowerInvariant() == "fifo" ? ReplacementPolicy.Fifo : ReplacementPolicy.Lru; break;
                case "--vram-interval": o.VramInterval = int.Parse(NextArg()); break;
                case "--max-steps": o.MaxSteps = long.Parse(NextArg()); break;
                case "--trace": o.Trace = true; break;
                case "--regs": o.Regs = true; break;
                case "--live": o.Live = true; break;
                case "--quiet": o.Quiet = true; break;
                case "--keys": o.Keys = true; break;
                case "--trigger": o.Trigger = NextArg()[0]; break;
                case "--key-at":
                    {
                        var p = NextArg().Split(':');
                        if (p.Length != 2 || p[1].Length != 1) throw new ArgumentException("--key-at espera N:C");
                        o.KeyAt.Add((long.Parse(p[0]), p[1][0])); break;
                    }
                default: throw new ArgumentException($"opção desconhecida '{args[i]}'");
            }
        }

        var asm = ProgramLoader.Load(o.File);
        if (!asm.Ok)
        {
            foreach (var e in asm.Errors) Console.Error.WriteLine($"{o.File}: {e}");
            return 3;
        }

        switch (o.Cmd)
        {
            case "dis": return Dis(asm);
            case "run": return RunProgram(o, asm);
            case "bench": return Bench(o, asm);
            default: Console.WriteLine(Usage); return 1;
        }
    }

    static MachineConfig MakeConfig(Options o, bool pipeline, bool cache) => new()
    {
        Pipeline = pipeline,
        Cache = new CacheConfig { Enabled = cache, Ways = o.Ways, BlockBytes = o.Block, Policy = o.Policy },
        VramRefreshInterval = o.VramInterval,
        KeyboardTrigger = o.Trigger,
    };

    static int Dis(AssemblyResult asm)
    {
        for (int a = 0; a + 3 < asm.Image.Length; a += 4)
        {
            uint w = BitConverter.ToUInt32(asm.Image, a);
            if (w == 0) continue;
            Console.WriteLine($"{a:X5}:  {w:X8}  {Disassembler.Disassemble(w, (uint)a)}");
        }
        return 0;
    }

    static int RunProgram(Options o, AssemblyResult asm)
    {
        var m = new Machine(MakeConfig(o, o.Pipeline, !o.NoCache));
        m.Load(asm.Image);
        string lastFrame = "";
        if (o.Live) Console.Write("\x1b[2J");
        int frames = 0;
        m.VramRefreshed += frame =>
        {
            lastFrame = frame;
            if (o.Quiet) return;
            frames++;
            if (o.Live) Console.Write("\x1b[H");
            Console.Write($"[VRAM após {m.Cpu.Metrics.Instructions} instruções]\n{frame}");
        };
        var pendingKeys = o.KeyAt.OrderBy(k => k.at).ToList();

        long steps = 0;
        while (!m.Halted && steps < o.MaxSteps)
        {
            if (o.Trace && !o.Pipeline)
            {
                uint pc = m.Cpu.Pc;
                uint raw = m.Bus.Devices[0].Read(pc, 4);
                Console.WriteLine($"{pc:X5}: {Disassembler.Disassemble(raw, pc)}");
            }
            m.Step(); steps++;
            while (pendingKeys.Count > 0 && m.Cpu.Metrics.Instructions >= pendingKeys[0].at)
            {
                m.Peripherals.KeyPressed(pendingKeys[0].key); pendingKeys.RemoveAt(0);
            }
            if (o.Keys && (steps & 63) == 0 && !Console.IsInputRedirected)
                while (Console.KeyAvailable) m.Peripherals.KeyPressed(Console.ReadKey(true).KeyChar);
        }
        if (o.Quiet) Console.Write(lastFrame);
        if (m.Peripherals.UartOutput.Length > 0)
            Console.WriteLine($"[UART] {m.Peripherals.UartOutput.ToString().TrimEnd()}");
        if (m.Cpu.Fault != null) Console.WriteLine($"FALHA: {m.Cpu.Fault}");
        else if (!m.Halted) Console.WriteLine($"(parou no limite de {o.MaxSteps} passos)");
        PrintStats(m);
        if (o.Regs)
        {
            for (int i = 0; i < 32; i += 4)
                Console.WriteLine(string.Join("  ", Enumerable.Range(i, 4).Select(k => $"x{k,-2}({RegisterFile.AbiNames[k],-4})={m.Cpu.Regs[k]:X8}")));
        }
        return m.Cpu.Fault != null ? 4 : 0;
    }

    static void PrintStats(Machine m)
    {
        var s = m.Cpu.Metrics;
        Console.WriteLine($"CPU: {m.Cpu.Name}  |  instruções: {s.Instructions}  ciclos: {s.Cycles}  CPI: {s.Cpi:F2}  tempo modelado: {s.TimePs / 1000.0:F1} ns (clock {m.Cpu.ClockPeriodPs} ps)");
        Console.WriteLine($"     stalls load-use: {s.DataStalls}  flushes de desvio: {s.ControlFlushes}  ciclos esperando memória: {s.MemStallCycles}  interrupções: {s.Interrupts}");
        if (m.Mmu.Cache is { } c)
            Console.WriteLine($"Cache: {c.Config.Lines} linhas, {c.Config.Ways} vias, bloco {c.Config.BlockBytes} B, {c.Config.Policy}  |  acertos: {c.Hits}  faltas: {c.Misses}  taxa de acerto: {c.HitRate:P1}  evicções: {c.Evictions}");
        else Console.WriteLine("Cache: desligada");
    }

    static int Bench(Options o, AssemblyResult asm)
    {
        Console.WriteLine($"{"configuração",-30} {"instr",10} {"ciclos",12} {"CPI",6} {"tempo (µs)",11} {"acertos",10} {"faltas",9} {"wall (ms)",10}");
        double baseline = 0;
        foreach (var (pipe, cache) in new[] { (false, false), (false, true), (true, false), (true, true) })
        {
            var cfg = MakeConfig(o, pipe, cache);
            cfg.VramRefreshInterval = 0;
            var m = new Machine(cfg);
            m.Load(asm.Image);
            var sw = Stopwatch.StartNew();
            bool done = m.Run(o.MaxSteps);
            sw.Stop();
            var s = m.Cpu.Metrics;
            double us = s.TimePs / 1e6;
            if (baseline == 0) baseline = us;
            string name = $"{(pipe ? "pipeline" : "ciclo único")} + {(cache ? "cache" : "sem cache")}";
            long hits = m.Mmu.Cache?.Hits ?? 0, miss = m.Mmu.Cache?.Misses ?? 0;
            Console.WriteLine($"{name,-30} {s.Instructions,10} {s.Cycles,12} {s.Cpi,6:F2} {us,11:F2} {hits,10} {miss,9} {sw.Elapsed.TotalMilliseconds,10:F1}"
                + (done ? "" : "  (limite de passos)") + (m.Cpu.Fault != null ? $"  FALHA: {m.Cpu.Fault}" : "") + $"   x{baseline / us:F2}");
        }
        Console.WriteLine("\n'tempo' = ciclos x período do clock do modelo (ciclo único 800 ps, pipeline 200 ps); o último valor é o ganho sobre 'ciclo único + sem cache'.");
        return 0;
    }
}
