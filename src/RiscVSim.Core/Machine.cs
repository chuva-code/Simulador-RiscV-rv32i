namespace RiscVSim.Core;

public sealed class MachineConfig
{
    public bool Pipeline { get; set; }
    public CacheConfig Cache { get; set; } = new();
    /// <summary>Acesso à RAM em ps (modelo: 1600 ps = 8 ciclos de um clock de 200 ps).</summary>
    public int RamAccessPs { get; set; } = 1600;
    /// <summary>Custo de cada palavra adicional na transferência de um bloco (burst).</summary>
    public int RamBurstPs { get; set; } = 200;
    /// <summary>Período do clock do ciclo único: soma dos estágios (200+100+200+200+100).</summary>
    public int SingleCyclePeriodPs { get; set; } = 800;
    /// <summary>Período do clock do pipeline: o estágio mais lento.</summary>
    public int PipelinePeriodPs { get; set; } = 200;
    /// <summary>A VRAM é mostrada a cada N instruções executadas.</summary>
    public int VramRefreshInterval { get; set; } = 1000;
    public char KeyboardTrigger { get; set; } = 'I';
}

/// <summary>Computador completo: CPU + MMU/cache + barramento + RAM + VRAM + periféricos.</summary>
public sealed class Machine
{
    public MachineConfig Config { get; }
    public Bus Bus { get; } = new();
    public MemoryBlock Ram { get; }
    public MemoryBlock Vram { get; }
    public Peripherals Peripherals { get; } = new();
    public Mmu Mmu { get; }
    public ICpu Cpu { get; }

    /// <summary>Disparado a cada VramRefreshInterval instruções (e ao final) com o texto ASCII da VRAM.</summary>
    public event Action<string>? VramRefreshed;

    long nextRefresh;
    byte[] lastImage = Array.Empty<byte>();

    public Machine(MachineConfig? config = null)
    {
        Config = config ?? new MachineConfig();
        Ram = new MemoryBlock("RAM", MemoryMap.RamBase, MemoryMap.RamSize);
        Vram = new MemoryBlock("VRAM", MemoryMap.VramBase, MemoryMap.VramSize);
        Peripherals.TriggerKey = Config.KeyboardTrigger;
        Bus.Attach(Ram); Bus.Attach(Vram); Bus.Attach(new ReservedArea()); Bus.Attach(Peripherals);
        Bus.Peripherals = Peripherals;
        Mmu = new Mmu(Bus, Config.Cache, Config.RamAccessPs, Config.RamBurstPs);
        Cpu = Config.Pipeline
            ? new PipelinedCpu(Mmu, Bus, Config.PipelinePeriodPs)
            : new SingleCycleCpu(Mmu, Bus, Config.SingleCyclePeriodPs);
        nextRefresh = Config.VramRefreshInterval;
    }

    public void Load(byte[] image)
    {
        lastImage = image;
        Ram.Clear(); Vram.Clear(); Peripherals.Reset(); Mmu.Cache?.Invalidate();
        Ram.LoadBytes(image);
        Cpu.Reset(MemoryMap.ResetPc);
        nextRefresh = Config.VramRefreshInterval;
    }

    public void Reset() => Load(lastImage);

    public bool Halted => Cpu.Halted;

    /// <summary>Um passo (instrução no ciclo único, ciclo de clock no pipeline). Retorna false quando a CPU parou.</summary>
    public bool Step()
    {
        if (Cpu.Halted) return false;
        Cpu.Step();
        if (Config.VramRefreshInterval > 0)
            while (Cpu.Metrics.Instructions >= nextRefresh)
            {
                nextRefresh += Config.VramRefreshInterval;
                VramRefreshed?.Invoke(VramDisplay.Render(Vram));
            }
        if (Cpu.Halted) VramRefreshed?.Invoke(VramDisplay.Render(Vram));
        return !Cpu.Halted;
    }

    /// <summary>Executa até parar ou até maxSteps passos. Retorna true se a CPU terminou.</summary>
    public bool Run(long maxSteps = long.MaxValue)
    {
        for (long n = 0; n < maxSteps; n++)
            if (!Step()) return true;
        return Cpu.Halted;
    }
}
