namespace RiscVSim.Core;

/// <summary>
/// Pipeline clássico de 5 estágios (IF, ID, EX, MEM, WB) com:
///  - forwarding de EX/MEM e MEM/WB para a ULA;
///  - stall de 1 ciclo em dependência load-use (inclui o valor rd do LDINC);
///  - desvios/saltos resolvidos em EX, predição "não tomado", flush de 2 instruções quando tomado;
///  - LDINC com duas escritas no WB (rd = dado da memória, rs1 = rs1 + 4); o rs1+4 sai da ULA em EX e também é encaminhado.
/// Interrupção: o pipeline para de buscar, esvazia (drain) e só então desvia para o vetor, o que mantém o PC preciso.
/// </summary>
public sealed class PipelinedCpu : ICpu
{
    struct IfId { public bool Valid; public uint Pc, Raw; public string? Err; }
    struct IdEx { public bool Valid; public uint Pc; public Instruction I; public Control C; public uint A, B; public string? Err; }
    struct ExMem { public bool Valid; public uint Pc; public Instruction I; public Control C; public uint Alu, Store, Inc; public string? Err; }
    struct MemWb { public bool Valid; public uint Pc; public Instruction I; public Control C; public uint Result, Inc; public string? Err; }

    readonly Mmu mmu; readonly Bus bus;
    IfId ifId; IdEx idEx; ExMem exMem; MemWb memWb;
    bool inIsr, draining; uint epc;

    public string Name => "Pipeline 5 estágios";
    public uint Pc { get; private set; }
    public RegisterFile Regs { get; } = new();
    public Metrics Metrics { get; } = new();
    public bool Halted { get; private set; }
    public string? Fault { get; private set; }
    public int ClockPeriodPs { get; }

    public PipelinedCpu(Mmu mmu, Bus bus, int periodPs = 200)
    {
        this.mmu = mmu; this.bus = bus; ClockPeriodPs = periodPs; Metrics.PeriodPs = periodPs;
        Reset(MemoryMap.ResetPc);
    }

    public void Reset(uint pc)
    {
        Pc = pc; Halted = false; Fault = null; inIsr = false; draining = false; epc = 0;
        ifId = default; idEx = default; exMem = default; memWb = default;
        Regs.Reset(); Metrics.Reset();
    }

    bool Empty() => !ifId.Valid && !idEx.Valid && !exMem.Valid && !memWb.Valid;

    /// <summary>[0]=IF (próximo PC a buscar), [1]=ID, [2]=EX, [3]=MEM, [4]=WB.</summary>
    public string[]? StageView()
    {
        static string Show(bool valid, uint pc, uint raw) => valid ? $"{pc:X5}: {Disassembler.Disassemble(raw, pc)}" : "(bolha)";
        return new[]
        {
            draining ? "(parado: esvaziando para interrupção)" : $"busca em {Pc:X5}",
            Show(ifId.Valid, ifId.Pc, ifId.Raw),
            Show(idEx.Valid, idEx.Pc, idEx.I.Raw),
            Show(exMem.Valid, exMem.Pc, exMem.I.Raw),
            Show(memWb.Valid, memWb.Pc, memWb.I.Raw),
        };
    }

    uint Forward(int reg, uint fallback)
    {
        if (reg == 0) return 0;
        if (exMem.Valid && exMem.Err == null)
        {
            if (exMem.C.RegWrite && exMem.I.Rd == reg)
            {
                if (!exMem.C.MemRead) return exMem.Alu;
                // valor ainda vem da memória: a detecção de load-use garante que não chegamos aqui
            }
            else if (exMem.C.PostInc && exMem.I.Rs1 == reg) return exMem.Inc;
        }
        if (memWb.Valid && memWb.Err == null)
        {
            if (memWb.C.RegWrite && memWb.I.Rd == reg) return memWb.Result;
            if (memWb.C.PostInc && memWb.I.Rs1 == reg) return memWb.Inc;
        }
        return fallback;
    }

    void TakeInterrupt()
    {
        epc = Pc; Pc = MemoryMap.IrqVector; inIsr = true; draining = false; bus.AckIrq();
        Metrics.Interrupts++; Metrics.Cycles++;
    }

    public void Step()
    {
        if (Halted) return;
        try
        {
            if (!draining && !inIsr && bus.IrqRequested) draining = true;
            if (draining && Empty()) { TakeInterrupt(); return; }

            int extra = 0;

            // ---------------- WB ----------------
            if (memWb.Valid)
            {
                if (memWb.Err != null) throw new IllegalInstructionException(memWb.Err);
                if (memWb.C.PostInc) Regs.Write(memWb.I.Rs1, memWb.Inc);
                if (memWb.C.RegWrite) Regs.Write(memWb.I.Rd, memWb.Result);
                Metrics.Instructions++;
                if (memWb.C.Halt) { Halted = true; Metrics.Cycles++; return; }
            }

            // ---------------- MEM ----------------
            MemWb nMemWb = default;
            if (exMem.Valid)
            {
                nMemWb = new MemWb { Valid = true, Pc = exMem.Pc, I = exMem.I, C = exMem.C, Inc = exMem.Inc, Err = exMem.Err };
                if (exMem.Err == null)
                {
                    if (exMem.C.MemRead)
                    {
                        uint raw = mmu.Read(exMem.Alu, exMem.C.MemSize);
                        extra = Math.Max(extra, mmu.ExtraCycles(ClockPeriodPs));
                        nMemWb.Result = exMem.C.PostInc ? raw : ControlUnit.ExtendLoad(raw, exMem.C.MemSize, exMem.C.MemUnsigned);
                    }
                    else if (exMem.C.MemWrite)
                    {
                        mmu.Write(exMem.Alu, exMem.Store, exMem.C.MemSize);
                        extra = Math.Max(extra, mmu.ExtraCycles(ClockPeriodPs));
                    }
                    else nMemWb.Result = exMem.Alu;
                }
            }

            // ---------------- EX ----------------
            ExMem nExMem = default; bool redirect = false; uint target = 0;
            if (idEx.Valid)
            {
                var e = idEx; var c = e.C; var i = e.I;
                nExMem = new ExMem { Valid = true, Pc = e.Pc, I = i, C = c, Err = e.Err };
                if (e.Err == null)
                {
                    uint a = Forward(i.Rs1, e.A), b = Forward(i.Rs2, e.B);
                    nExMem.Store = b;
                    if (c.Lui) nExMem.Alu = (uint)i.Imm;
                    else if (c.Auipc) nExMem.Alu = e.Pc + (uint)i.Imm;
                    else if (c.Jal) { nExMem.Alu = e.Pc + 4; redirect = true; target = e.Pc + (uint)i.Imm; }
                    else if (c.Jalr) { nExMem.Alu = e.Pc + 4; redirect = true; target = (a + (uint)i.Imm) & ~1u; }
                    else if (c.Branch) { if (Alu.BranchTaken(i.Op, a, b)) { redirect = true; target = e.Pc + (uint)i.Imm; } }
                    else if (c.PostInc) { nExMem.Alu = a; nExMem.Inc = a + 4; }
                    else if (c.MemRead || c.MemWrite) nExMem.Alu = a + (uint)i.Imm;
                    else if (c.Mret) { redirect = true; target = epc; inIsr = false; }
                    else if (!c.Halt) nExMem.Alu = Alu.Execute(i.Op, a, c.AluSrcImm ? (uint)i.Imm : b);
                }
            }

            // ---------------- ID + IF ----------------
            IdEx nIdEx = default; IfId nIfId = default;
            if (redirect)
            {
                // instruções em IF e ID estavam no caminho errado
                Pc = target; Metrics.ControlFlushes++;
            }
            else
            {
                bool stall = false;
                if (ifId.Valid)
                {
                    var ins = Decoder.Decode(ifId.Raw);
                    var c = ControlUnit.Generate(ins);
                    string? err = ifId.Err ?? (c.Illegal ? $"Instrução ilegal 0x{ifId.Raw:X8}" : null);

                    // load-use: a instrução em EX é um load (ou LDINC) cujo rd é lido agora
                    if (idEx.Valid && idEx.Err == null && idEx.C.MemRead && idEx.C.RegWrite && idEx.I.Rd != 0 && err == null)
                    {
                        int rd = idEx.I.Rd;
                        if ((ControlUnit.UsesRs1(ins.Op) && ins.Rs1 == rd) || (ControlUnit.UsesRs2(ins.Op) && ins.Rs2 == rd))
                            stall = true;
                    }

                    if (stall)
                    {
                        nIfId = ifId; Metrics.DataStalls++;
                    }
                    else
                    {
                        nIdEx = new IdEx { Valid = true, Pc = ifId.Pc, I = ins, C = c, A = Regs[ins.Rs1], B = Regs[ins.Rs2], Err = err };
                    }
                }

                if (!stall)
                {
                    bool haltInFlight = (nIdEx.Valid && nIdEx.C.Halt && nIdEx.Err == null)
                                     || (nExMem.Valid && nExMem.C.Halt && nExMem.Err == null)
                                     || (nMemWb.Valid && nMemWb.C.Halt && nMemWb.Err == null);
                    if (!draining && !haltInFlight)
                    {
                        nIfId = new IfId { Valid = true, Pc = Pc };
                        try
                        {
                            nIfId.Raw = mmu.Read(Pc, 4);
                            extra = Math.Max(extra, mmu.ExtraCycles(ClockPeriodPs));
                        }
                        catch (SimulatorException ex) { nIfId.Err = ex.Message; }   // só vira falha se chegar ao WB
                        Pc += 4;
                    }
                }
            }

            ifId = nIfId; idEx = nIdEx; exMem = nExMem; memWb = nMemWb;
            Metrics.Cycles += 1 + extra; Metrics.MemStallCycles += extra;
        }
        catch (SimulatorException e)
        {
            Fault = $"{e.Message} (PC=0x{Pc:X8})"; Halted = true;
        }
    }
}
