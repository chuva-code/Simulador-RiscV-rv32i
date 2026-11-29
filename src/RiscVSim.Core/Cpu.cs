namespace RiscVSim.Core;

public sealed class Metrics
{
    public long Cycles, Instructions, DataStalls, ControlFlushes, MemStallCycles, Interrupts;
    public int PeriodPs;
    public double Cpi => Instructions == 0 ? 0 : (double)Cycles / Instructions;
    public long TimePs => Cycles * PeriodPs;
    public void Reset() { Cycles = Instructions = DataStalls = ControlFlushes = MemStallCycles = Interrupts = 0; }
}

public interface ICpu
{
    string Name { get; }
    uint Pc { get; }
    RegisterFile Regs { get; }
    Metrics Metrics { get; }
    bool Halted { get; }
    string? Fault { get; }
    int ClockPeriodPs { get; }
    /// <summary>Single-cycle: executa 1 instrução. Pipeline: avança 1 ciclo de clock.</summary>
    void Step();
    void Reset(uint pc);
    /// <summary>Descrição do que há em cada estágio (null no ciclo único).</summary>
    string[]? StageView();
}

/// <summary>Processador de ciclo único: busca, decodifica, executa, acessa memória e escreve de volta numa só "passada".</summary>
public sealed class SingleCycleCpu : ICpu
{
    readonly Mmu mmu; readonly Bus bus;
    bool inIsr; uint epc;
    public string Name => "Ciclo único";
    public uint Pc { get; private set; }
    public RegisterFile Regs { get; } = new();
    public Metrics Metrics { get; } = new();
    public bool Halted { get; private set; }
    public string? Fault { get; private set; }
    public int ClockPeriodPs { get; }

    public SingleCycleCpu(Mmu mmu, Bus bus, int periodPs = 800)
    {
        this.mmu = mmu; this.bus = bus; ClockPeriodPs = periodPs; Metrics.PeriodPs = periodPs;
        Reset(MemoryMap.ResetPc);
    }

    public void Reset(uint pc)
    {
        Pc = pc; Halted = false; Fault = null; inIsr = false; epc = 0;
        Regs.Reset(); Metrics.Reset();
    }

    public string[]? StageView() => null;

    void TakeInterrupt()
    {
        epc = Pc; Pc = MemoryMap.IrqVector; inIsr = true; bus.AckIrq();
        Metrics.Interrupts++; Metrics.Cycles++;
    }

    public void Step()
    {
        if (Halted) return;
        try
        {
            if (!inIsr && bus.IrqRequested) { TakeInterrupt(); return; }

            // 1) Busca
            uint raw = mmu.Read(Pc, 4);
            int stall = mmu.ExtraCycles(ClockPeriodPs);
            // 2) Decodificação + controle
            var ins = Decoder.Decode(raw);
            var c = ControlUnit.Generate(ins);
            if (c.Illegal) throw new IllegalInstructionException($"Instrução ilegal 0x{raw:X8}");
            uint a = Regs[ins.Rs1], b = Regs[ins.Rs2];
            uint pc4 = Pc + 4, next = pc4;
            uint result = 0; bool writeRd = c.RegWrite; bool inc = false; uint incVal = 0;

            // 3) Execução (ULA) / 4) memória
            if (c.Lui) result = (uint)ins.Imm;
            else if (c.Auipc) result = Pc + (uint)ins.Imm;
            else if (c.Jal) { result = pc4; next = Pc + (uint)ins.Imm; }
            else if (c.Jalr) { result = pc4; next = (a + (uint)ins.Imm) & ~1u; }
            else if (c.Branch) { if (Alu.BranchTaken(ins.Op, a, b)) next = Pc + (uint)ins.Imm; }
            else if (c.PostInc)
            {
                result = mmu.Read(a, 4);
                stall += mmu.ExtraCycles(ClockPeriodPs);
                inc = true; incVal = a + 4;
            }
            else if (c.MemRead)
            {
                uint raw2 = mmu.Read(a + (uint)ins.Imm, c.MemSize);
                stall += mmu.ExtraCycles(ClockPeriodPs);
                result = ControlUnit.ExtendLoad(raw2, c.MemSize, c.MemUnsigned);
            }
            else if (c.MemWrite)
            {
                mmu.Write(a + (uint)ins.Imm, b, c.MemSize);
                stall += mmu.ExtraCycles(ClockPeriodPs);
            }
            else if (c.Mret) { next = epc; inIsr = false; }
            else if (c.Halt) { Halted = true; next = Pc; }
            else result = Alu.Execute(ins.Op, a, c.AluSrcImm ? (uint)ins.Imm : b);

            // 5) Escrita no banco de registradores (LDINC: duas portas; o valor lido da memória vence se rd == rs1)
            if (inc) Regs.Write(ins.Rs1, incVal);
            if (writeRd) Regs.Write(ins.Rd, result);

            Metrics.Cycles += 1 + stall; Metrics.MemStallCycles += stall; Metrics.Instructions++;
            Pc = next;
        }
        catch (SimulatorException e)
        {
            Fault = $"{e.Message} (PC=0x{Pc:X8})"; Halted = true;
        }
    }
}
