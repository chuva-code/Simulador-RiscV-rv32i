using RiscVSim.Core;

namespace RiscVSim.Tests;

public static class Tests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Codificação conhecida (addi/add/sub/lw/sw/beq/jal/lui/sistema)", KnownEncodings);
        yield return ("Encoder -> Decoder preserva campos (todas as instruções)", RoundTrip);
        yield return ("Decoder: imediatos com extensão de sinal", ImmediateSignExtension);
        yield return ("Decoder: opcode inválido vira Illegal", IllegalDecode);
        yield return ("Registrador x0 é sempre zero", X0Hardwired);
        yield return ("ULA tipo R e tipo I (ambos os processadores)", AluAll);
        yield return ("Desvios condicionais (6 tipos, tomado e não tomado)", Branches);
        yield return ("Load/Store: lw, sw, lb, lbu, lh, lhu, sb, sh", LoadStore);
        yield return ("JAL/JALR/AUIPC/LUI", Jumps);
        yield return ("LDINC básico: rd = MEM[rs1], rs1 += 4", LdincBasic);
        yield return ("LDINC com rd == rs1: vale o dado lido", LdincRdEqualsRs1);
        yield return ("LDINC com rd = x0 ainda incrementa rs1", LdincRdZero);
        yield return ("LDINC encadeado (forwarding do rs1+4)", LdincChained);
        yield return ("LDINC seguido de uso do rd (load-use no pipeline)", LdincLoadUse);
        yield return ("LDINC desalinhado gera falha", LdincMisaligned);
        yield return ("LDINC codifica no opcode custom-0 (0x0B)", LdincEncoding);
        yield return ("Mapa de memória: RAM, VRAM, reservada, MMIO, não mapeado", MemoryMapTests);
        yield return ("VRAM: texto ASCII escrito com sw aparece na renderização", VramRender);
        yield return ("VRAM: evento de atualização a cada N instruções", VramInterval);
        yield return ("UART: escrita no periférico acumula texto", Uart);
        yield return ("Cache: mapeamento direto conta faltas por conflito", CacheDirectMapped);
        yield return ("Cache: LRU e FIFO escolhem vítimas diferentes", CacheLruVsFifo);
        yield return ("Cache: write-through mantém RAM e cache coerentes", CacheWriteThrough);
        yield return ("Cache: MMIO não passa pela cache", CacheMmioUncached);
        yield return ("Cache: configuração padrão tem 256 linhas", CacheDefault256);
        yield return ("Interrupção: rotina executa e MRET devolve o fluxo (ambos)", InterruptBasic);
        yield return ("Interrupção desabilitada não é atendida", InterruptDisabled);
        yield return ("Interrupção só dispara com a tecla específica", InterruptTriggerKey);
        yield return ("Interrupção: segunda tecla durante a ISR espera o MRET", InterruptNested);
        yield return ("Pipeline: ciclos exatos sem hazards (N+5)", PipelineIdealCycles);
        yield return ("Pipeline: load-use custa exatamente 1 ciclo", PipelineLoadUse);
        yield return ("Pipeline: desvio tomado custa 2 ciclos, não tomado 0", PipelineBranchPenalty);
        yield return ("Pipeline: forwarding evita stalls em dependência ULA", PipelineForwarding);
        yield return ("Pipeline mais rápido que ciclo único em programa com cache", PipelineFaster);
        yield return ("Montador: labels, li grande, la, pseudo-instruções", AssemblerFeatures);
        yield return ("Montador: erros de sintaxe são reportados", AssemblerErrors);
        yield return ("Programa de teste completo: resultados corretos (ciclo único)", () => FullProgram(false));
        yield return ("Programa de teste completo: resultados corretos (pipeline)", () => FullProgram(true));
        yield return ("Diferencial: 300 programas aleatórios (ciclo único x pipeline x cache)", FuzzDifferential);
        yield return ("Diferencial: interrupção em ponto aleatório não altera o resultado", FuzzWithInterrupts);
    }

    // ---------------------------------------------------------------- codificação
    static void KnownEncodings()
    {
        T.Eq(0x00500093u, Encoder.Encode(Op.Addi, 1, 0, imm: 5), "addi x1,x0,5");
        T.Eq(0x002081B3u, Encoder.Encode(Op.Add, 3, 1, 2), "add x3,x1,x2");
        T.Eq(0x402081B3u, Encoder.Encode(Op.Sub, 3, 1, 2), "sub x3,x1,x2");
        T.Eq(0x00812283u, Encoder.Encode(Op.Lw, 5, 2, imm: 8), "lw x5,8(x2)");
        T.Eq(0x00512423u, Encoder.Encode(Op.Sw, 0, 2, 5, 8), "sw x5,8(x2)");
        T.Eq(0x00208463u, Encoder.Encode(Op.Beq, 0, 1, 2, 8), "beq x1,x2,8");
        T.Eq(0x008000EFu, Encoder.Encode(Op.Jal, 1, imm: 8), "jal x1,8");
        T.Eq(0x123450B7u, Encoder.Encode(Op.Lui, 1, imm: 0x12345000), "lui x1,0x12345");
        T.Eq(0x00000073u, Encoder.Encode(Op.Ecall), "ecall");
        T.Eq(0x00100073u, Encoder.Encode(Op.Ebreak), "ebreak");
    }

    static void RoundTrip()
    {
        var rnd = new Random(1);
        foreach (Op op in Enum.GetValues<Op>())
        {
            if (op == Op.Illegal || !Encoder.TryFormat(op, out Fmt fmt)) continue;
            for (int k = 0; k < 200; k++)
            {
                int rd = rnd.Next(32), rs1 = rnd.Next(32), rs2 = rnd.Next(32), imm = 0;
                switch (fmt)
                {
                    case Fmt.I: case Fmt.Load: case Fmt.Store: imm = rnd.Next(-2048, 2048); break;
                    case Fmt.Shift: imm = rnd.Next(32); break;
                    case Fmt.B: imm = rnd.Next(-2048, 2048) * 2; break;
                    case Fmt.J: imm = rnd.Next(-(1 << 19), 1 << 19) * 2; break;
                    case Fmt.U: imm = (int)((uint)rnd.Next(0, 1 << 20) << 12); break;
                }
                uint w = Encoder.Encode(op, rd, rs1, rs2, imm);
                var d = Decoder.Decode(w);
                T.Eq(op, d.Op, $"op de {op}");
                switch (fmt)
                {
                    case Fmt.R: T.True(d.Rd == rd && d.Rs1 == rs1 && d.Rs2 == rs2, $"{op} regs"); break;
                    case Fmt.I: case Fmt.Load: case Fmt.Shift: T.True(d.Rd == rd && d.Rs1 == rs1 && d.Imm == imm, $"{op} {imm}"); break;
                    case Fmt.Store: T.True(d.Rs1 == rs1 && d.Rs2 == rs2 && d.Imm == imm, $"{op} {imm}"); break;
                    case Fmt.B: T.True(d.Rs1 == rs1 && d.Rs2 == rs2 && d.Imm == imm, $"{op} {imm}"); break;
                    case Fmt.U: T.True(d.Rd == rd && d.Imm == imm, $"{op} {imm:X}"); break;
                    case Fmt.J: T.True(d.Rd == rd && d.Imm == imm, $"{op} {imm}"); break;
                    case Fmt.Ldinc: T.True(d.Rd == rd && d.Rs1 == rs1, "ldinc regs"); break;
                }
            }
        }
    }

    static void ImmediateSignExtension()
    {
        T.Eq(-1, Decoder.Decode(Encoder.Encode(Op.Addi, 1, 0, imm: -1)).Imm, "addi -1");
        T.Eq(-2048, Decoder.Decode(Encoder.Encode(Op.Lw, 1, 0, imm: -2048)).Imm, "lw -2048");
        T.Eq(-4, Decoder.Decode(Encoder.Encode(Op.Sw, 0, 1, 2, -4)).Imm, "sw -4");
        T.Eq(-8, Decoder.Decode(Encoder.Encode(Op.Bne, 0, 1, 2, -8)).Imm, "bne -8");
        T.Eq(-1048576, Decoder.Decode(Encoder.Encode(Op.Jal, 1, imm: -1048576)).Imm, "jal -1MiB");
        T.Eq(unchecked((int)0xFFFFF000), Decoder.Decode(Encoder.Encode(Op.Lui, 1, imm: unchecked((int)0xFFFFF000))).Imm, "lui");
    }

    static void IllegalDecode()
    {
        T.Eq(Op.Illegal, Decoder.Decode(0).Op, "palavra 0");
        T.Eq(Op.Illegal, Decoder.Decode(0xFFFFFFFF).Op, "palavra -1");
        T.Eq(Op.Illegal, Decoder.Decode(0x02000033).Op, "mul (extensão M) não é RV32I");
    }

    // ---------------------------------------------------------------- CPU
    static void X0Hardwired()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run("addi x0, x0, 55\n addi x1, x0, 7\n add x0, x1, x1\n ecall", p);
            T.Eq(0u, T.Reg(m, 0), "x0");
            T.Eq(7u, T.Reg(m, 1), "x1");
        }
    }

    const string AluProg = @"
        li t0, 0x0F0F
        li t1, 0x00FF
        li t3, -64
        li s0, 5
        and  a0, t0, t1
        or   a1, t0, t1
        xor  a2, t0, t1
        sub  a3, t1, t0
        sll  a4, t1, s0
        srl  a5, t0, s0
        sra  a6, t3, s0
        slt  a7, t3, t1
        sltu s1, t3, t1
        add  s2, t0, t1
        andi s3, t0, 0xFF
        ori  s4, t1, 0x700
        xori s5, t1, -1
        slti s6, t3, 0
        sltiu s7, t1, 256
        slli s8, t1, 4
        srli s9, t3, 28
        srai s10, t3, 3
        addi s11, t0, -1
        ecall";

    static void AluAll()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run(AluProg, p);
            string w = p ? "pipeline" : "ciclo único";
            T.Eq(0x000Fu, T.Reg(m, 10), $"and ({w})");
            T.Eq(0x0FFFu, T.Reg(m, 11), "or");
            T.Eq(0x0FF0u, T.Reg(m, 12), "xor");
            T.Eq(unchecked((uint)(0xFF - 0xF0F)), T.Reg(m, 13), "sub");
            T.Eq(0xFFu << 5, T.Reg(m, 14), "sll");
            T.Eq(0x0F0Fu >> 5, T.Reg(m, 15), "srl");
            T.Eq(unchecked((uint)(-64 >> 5)), T.Reg(m, 16), "sra");
            T.Eq(1u, T.Reg(m, 17), "slt");
            T.Eq(0u, T.Reg(m, 9), "sltu");
            T.Eq(0x0F0Fu + 0xFFu, T.Reg(m, 18), "add");
            T.Eq(0x0Fu, T.Reg(m, 19), "andi");
            T.Eq(0x7FFu, T.Reg(m, 20), "ori");
            T.Eq(~0xFFu, T.Reg(m, 21), "xori");
            T.Eq(1u, T.Reg(m, 22), "slti");
            T.Eq(1u, T.Reg(m, 23), "sltiu");
            T.Eq(0xFF0u, T.Reg(m, 24), "slli");
            T.Eq(unchecked((uint)-64) >> 28, T.Reg(m, 25), "srli");
            T.Eq(unchecked((uint)(-64 >> 3)), T.Reg(m, 26), "srai");
            T.Eq(0x0F0Eu, T.Reg(m, 27), "addi");
        }
    }

    static void Branches()
    {
        // para cada tipo: (a, b, tomado?)
        var cases = new (string op, int a, int b, bool taken)[]
        {
            ("beq",5,5,true),("beq",5,6,false),("bne",5,6,true),("bne",5,5,false),
            ("blt",-1,1,true),("blt",1,-1,false),("bge",1,-1,true),("bge",-1,1,false),("bge",3,3,true),
            ("bltu",1,-1,true),("bltu",-1,1,false),("bgeu",-1,1,true),("bgeu",1,-1,false),("bgeu",4,4,true)
        };
        foreach (bool p in new[] { false, true })
            foreach (var (op, a, b, taken) in cases)
            {
                var m = T.Run($"li t0,{a}\n li t1,{b}\n li a0,0\n {op} t0,t1,yes\n li a0,1\n j end\n yes: li a0,2\n end: ecall", p);
                T.Eq(taken ? 2u : 1u, T.Reg(m, 10), $"{op} {a},{b} (pipeline={p})");
            }
        // desvio para trás (laço)
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run("li t0,10\n li a0,0\n lp: add a0,a0,t0\n addi t0,t0,-1\n bnez t0,lp\n ecall", p);
            T.Eq(55u, T.Reg(m, 10), "soma 1..10");
        }
    }

    static void LoadStore()
    {
        const string prog = @"
            li s0, 0x1000
            li t0, 0x8081F2A3
            sw t0, 0(s0)
            lw a0, 0(s0)
            lb a1, 0(s0)     # 0xA3 -> sinal
            lbu a2, 0(s0)
            lb a3, 1(s0)     # 0xF2
            lh a4, 0(s0)     # 0xF2A3
            lhu a5, 2(s0)    # 0x8081
            lh a6, 2(s0)
            li t1, 0x5A
            sb t1, 5(s0)
            li t1, 0xBEEF
            sh t1, 6(s0)
            lw a7, 4(s0)
            sw t0, -4(s0)    # offset negativo
            lw s1, -4(s0)
            ecall";
        foreach (bool p in new[] { false, true })
            foreach (bool c in new[] { false, true })
            {
                var m = T.Run(prog, p, c);
                string w = $"(pipeline={p}, cache={c})";
                T.Eq(0x8081F2A3u, T.Reg(m, 10), "lw " + w);
                T.Eq(0xFFFFFFA3u, T.Reg(m, 11), "lb " + w);
                T.Eq(0xA3u, T.Reg(m, 12), "lbu " + w);
                T.Eq(0xFFFFFFF2u, T.Reg(m, 13), "lb +1 " + w);
                T.Eq(0xFFFFF2A3u, T.Reg(m, 14), "lh " + w);
                T.Eq(0x8081u, T.Reg(m, 15), "lhu " + w);
                T.Eq(0xFFFF8081u, T.Reg(m, 16), "lh +2 " + w);
                T.Eq(0xBEEF5A00u, T.Reg(m, 17), "sb/sh " + w);
                T.Eq(0x8081F2A3u, T.Reg(m, 9), "offset negativo " + w);
            }
    }

    static void Jumps()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run(@"
                li a0, 0
                call f          # jal ra
                addi a0, a0, 100
                j done
            f:  addi a0, a0, 1
                ret             # jalr x0, ra
            done:
                auipc a1, 0     # a1 = PC desta instrução
                lui a2, 0xABCDE
                la t0, tgt
                jalr t1, 0(t0)  # t1 = endereço de retorno
                li a3, 99       # não executa
            tgt: ecall", p);
            T.Eq(101u, T.Reg(m, 10), "call/ret");
            T.Eq(0xABCDE000u, T.Reg(m, 12), "lui");
            T.True(T.Reg(m, 13) == 0, "instrução depois do jalr não deve executar");
            T.Eq(T.Reg(m, 11) + 0x14, T.Reg(m, 6), "auipc em 0x18 e link do jalr em 0x2C");
        }
    }

    // ---------------------------------------------------------------- LDINC
    static void LdincBasic()
    {
        foreach (bool p in new[] { false, true })
            foreach (bool c in new[] { false, true })
            {
                var m = T.Run(@"
                    la s0, data
                    ldinc a0, (s0)
                    ldinc a1, (s0)
                    ldinc a2, 0(s0)
                    ecall
                .org 0x400
                data: .word 111, 222, 333, 444", p, c);
                T.Eq(111u, T.Reg(m, 10), $"primeiro (p={p},c={c})");
                T.Eq(222u, T.Reg(m, 11), "segundo");
                T.Eq(333u, T.Reg(m, 12), "terceiro");
                T.Eq(0x400u + 12, T.Reg(m, 8), "ponteiro avançou 3 palavras");
            }
    }

    static void LdincRdEqualsRs1()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run(@"
                la a0, data
                ldinc a0, (a0)    # rd == rs1: o valor lido prevalece
                mv a1, a0
                ecall
            .org 0x400
            data: .word 0x77, 0x88", p);
            T.Eq(0x77u, T.Reg(m, 10), $"a0 = dado lido (pipeline={p})");
            T.Eq(0x77u, T.Reg(m, 11), "uso imediato");
        }
    }

    static void LdincRdZero()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run(@"
                la s0, data
                ldinc x0, (s0)
                ldinc a0, (s0)
                ecall
            .org 0x400
            data: .word 5, 6", p);
            T.Eq(6u, T.Reg(m, 10), "rs1 foi incrementado mesmo com rd = x0");
            T.Eq(0u, T.Reg(m, 0), "x0 continua zero");
        }
    }

    static void LdincChained()
    {
        // três LDINC consecutivos dependem do rs1+4 do anterior (forwarding sem stall)
        var m = T.Run(@"
            la s0, data
            ldinc a0, (s0)
            ldinc a1, (s0)
            ldinc a2, (s0)
            ldinc a3, (s0)
            add a4, s0, zero
            ecall
        .org 0x400
        data: .word 1, 2, 3, 4", true);
        T.Eq(1u, T.Reg(m, 10), "a0"); T.Eq(2u, T.Reg(m, 11), "a1"); T.Eq(3u, T.Reg(m, 12), "a2"); T.Eq(4u, T.Reg(m, 13), "a3");
        T.Eq(0x410u, T.Reg(m, 14), "ponteiro final lido logo após o último LDINC");
        long stalls = m.Cpu.Metrics.DataStalls;
        T.Eq(0L, stalls, "encadeamento via rs1 não gera stall");
    }

    static void LdincLoadUse()
    {
        var m = T.Run(@"
            la s0, data
            ldinc a0, (s0)
            addi a1, a0, 1      # usa o rd do LDINC: load-use
            ecall
        .org 0x400
        data: .word 41", true);
        T.Eq(42u, T.Reg(m, 11), "valor encaminhado após stall");
        T.Eq(1L, m.Cpu.Metrics.DataStalls, "um stall");
    }

    static void LdincMisaligned()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = T.Run("li s0, 0x402\n ldinc a0, (s0)\n ecall", p);
            T.True(m.Cpu.Fault != null && m.Cpu.Fault.Contains("desalinhado"), "esperava falha de alinhamento");
        }
    }

    static void LdincEncoding()
    {
        uint w = Encoder.Encode(Op.Ldinc, 10, 11);
        T.Eq(0x0Bu, w & 0x7F, "opcode custom-0");
        T.Eq(10, (int)((w >> 7) & 31), "rd");
        T.Eq(11, (int)((w >> 15) & 31), "rs1");
        T.Eq("ldinc a0, (a1)", Disassembler.Disassemble(w), "disassembler");
    }

    // ---------------------------------------------------------------- memória / E/S
    static void MemoryMapTests()
    {
        var m = T.Run(@"
            li t0, 0x7FFFC
            li t1, 0xAB
            sw t1, 0(t0)        # último word da RAM
            lw a0, 0(t0)
            li t0, 0x80000
            sw t1, 0(t0)        # primeiro word da VRAM
            lw a1, 0(t0)
            li t0, 0x8FFFC
            sw t1, 0(t0)        # último word da VRAM
            ecall");
        T.Eq(0xABu, T.Reg(m, 10), "RAM"); T.Eq(0xABu, T.Reg(m, 11), "VRAM");
        T.Eq(0xABu, m.Vram.PeekWord(0xFFFC), "VRAM final");
        foreach (var (addr, name) in new[] { (0x90000u, "reservada início"), (0x9FBFCu, "reservada fim"), (0xA0000u, "além do MMIO"), (0x12345678u, "não mapeado") })
        {
            foreach (bool p in new[] { false, true })
            {
                var f = T.Run($"li t0, {addr}\n lw a0, 0(t0)\n ecall", p);
                T.True(f.Cpu.Fault != null, $"leitura em {name} deveria falhar");
                var g = T.Run($"li t0, {addr}\n sw t0, 0(t0)\n ecall", p);
                T.True(g.Cpu.Fault != null, $"escrita em {name} deveria falhar");
            }
        }
    }

    static void VramRender()
    {
        var m = T.Run(@"
            li t0, 0x80000
            li t1, 0x4C4C4548     # 'H','E','L','L' (little endian)
            sw t1, 0(t0)
            li t1, 0x4F
            sw t1, 4(t0)          # 'O'
            ecall");
        string screen = VramDisplay.Render(m.Vram);
        T.True(screen.Contains("|HELLO"), "tela deveria começar com HELLO");
        T.Eq(28, screen.Split('\n').Length, "25 linhas + 2 bordas + string vazia depois do último \\n");
    }

    static void VramInterval()
    {
        foreach (bool p in new[] { false, true })
        {
            int frames = 0;
            var res = Assembler.Assemble("li t0, 100\n lp: addi t0,t0,-1\n bnez t0, lp\n ecall");
            var cfg = new MachineConfig { Pipeline = p, VramRefreshInterval = 50 };
            cfg.Cache.Enabled = false; cfg.RamAccessPs = 0;
            var m = new Machine(cfg);
            m.VramRefreshed += _ => frames++;
            m.Load(res.Image);
            m.Run();
            long instr = m.Cpu.Metrics.Instructions;      // 1 + 100*2 + 1 = 202
            T.Eq(202L, instr, "instruções");
            T.Eq((int)(instr / 50) + 1, frames, $"quadros (a cada 50 + o quadro final), pipeline={p}");
        }
    }

    static void Uart()
    {
        var m = T.Run("li t0, 0x9FC00\n li t1, 72\n sw t1, 0(t0)\n li t1, 105\n sw t1, 0(t0)\n ecall");
        T.Eq("Hi", m.Peripherals.UartOutput.ToString(), "saída UART");
    }

    // ---------------------------------------------------------------- cache
    static Machine CacheMachine(string prog, int ways, ReplacementPolicy pol, bool pipeline = false) =>
        T.Run(prog, pipeline, true, true, tweak: c => { c.Cache.Ways = ways; c.Cache.Policy = pol; });

    static void CacheDirectMapped()
    {
        // 256 linhas, bloco de 16 B, mapeamento direto => 4096 B por "volta". 0x4000 e 0x5000 caem na mesma linha.
        string prog = @"
            li s0, 0x4000
            li s1, 0x5000
            li s2, 10
        lp: lw t0, 0(s0)
            lw t1, 0(s1)
            addi s2, s2, -1
            bnez s2, lp
            ecall";
        var m = CacheMachine(prog, 1, ReplacementPolicy.Lru);
        var c = m.Mmu.Cache!;
        // 10 voltas x 2 leituras de dados = 20 faltas por conflito; o código (poucas linhas) falta só na 1ª vez
        T.True(c.ReadMisses >= 20, $"faltas de leitura >= 20, obtido {c.ReadMisses}");
        var m4 = CacheMachine(prog, 4, ReplacementPolicy.Lru);
        T.True(m4.Mmu.Cache!.ReadMisses < c.ReadMisses / 3, "4 vias elimina o conflito");
        T.Eq(0L, m4.Mmu.Cache.Evictions, "sem evicções com 4 vias");
        T.True(c.Evictions >= 18, "mapeamento direto evicta a cada acesso");
    }

    static void CacheLruVsFifo()
    {
        // 2 vias (128 conjuntos x 16 B = 2048 B de passo). Blocos A,B,C no mesmo conjunto.
        // Sequência: A B A C A  -> LRU mantém A (acerta), FIFO expulsa A ao trazer C (falta no último A).
        const string prog = @"
            li s0, 0x4000      # A
            li s1, 0x4800      # B
            li s2, 0x5000      # C
            lw t0, 0(s0)
            lw t0, 0(s1)
            lw t0, 0(s0)
            lw t0, 0(s2)
            lw t0, 0(s0)
            ecall";
        var lru = CacheMachine(prog, 2, ReplacementPolicy.Lru).Mmu.Cache!;
        var fifo = CacheMachine(prog, 2, ReplacementPolicy.Fifo).Mmu.Cache!;
        // contamos só as faltas de DADOS: total - faltas do código (iguais nos dois casos)
        T.Eq(fifo.ReadMisses - 1, lru.ReadMisses, "FIFO tem exatamente 1 falta a mais que LRU");
    }

    static void CacheWriteThrough()
    {
        var m = T.Run(@"
            li s0, 0x4000
            lw t0, 0(s0)        # traz o bloco para a cache
            li t1, 0x1234
            sw t1, 0(s0)        # write-hit: atualiza cache e RAM
            lw a0, 0(s0)        # lê da cache
            li s1, 0x4010
            sw t1, 0(s1)        # write-miss: só RAM (no-write-allocate)
            lw a1, 0(s1)
            ecall", false, true);
        T.Eq(0x1234u, T.Reg(m, 10), "leitura após write-hit");
        T.Eq(0x1234u, T.Reg(m, 11), "leitura após write-miss");
        T.Eq(0x1234u, T.Mem(m, 0x4000), "RAM atualizada (write-through)");
        T.Eq(0x1234u, T.Mem(m, 0x4010), "RAM atualizada (write-miss)");
        T.Eq(1L, m.Mmu.Cache!.WriteHits, "um write-hit");
        T.True(m.Mmu.Cache.WriteMisses >= 1, "write-miss contado");
    }

    static void CacheMmioUncached()
    {
        var m = T.Run("li t0, 0x9FC00\n li t1, 65\n sw t1, 0(t0)\n sw t1, 0(t0)\n ecall", false, true);
        T.Eq("AA", m.Peripherals.UartOutput.ToString(), "ambas as escritas chegam ao periférico");
        T.Eq(0L, m.Mmu.Cache!.WriteHits + m.Mmu.Cache.WriteMisses, "MMIO não é contado na cache");
    }

    static void CacheDefault256()
    {
        var cfg = new CacheConfig();
        T.Eq(256, cfg.Lines, "linhas padrão");
        var c = new Cache(cfg);
        T.Eq(64, c.Sets, "4 vias => 64 conjuntos");
        T.Eq(256, c.Dump().Count(), "256 linhas no total");
    }

    // ---------------------------------------------------------------- interrupção
    const string IrqProg = @"
        j main
    .org 0x100
    isr: la t6, cnt
         lw t5, 0(t6)
         addi t5, t5, 1
         sw t5, 0(t6)
         mret
    .org 0x200
    main: li t0, 0x9FC20
          li t1, 1
          sw t1, 0(t0)
          li a0, 0
          li a1, 3000
    lp:   addi a0, a0, 1
          bne a0, a1, lp
          ecall
    .org 0x800
    cnt:  .word 0";

    static void RunWithKeys(Machine m, params (long at, char key)[] keys)
    {
        int k = 0;
        while (!m.Halted)
        {
            m.Step();
            while (k < keys.Length && m.Cpu.Metrics.Instructions >= keys[k].at) m.Peripherals.KeyPressed(keys[k++].key);
        }
    }

    static Machine NewMachine(string asm, bool pipeline)
    {
        var res = Assembler.Assemble(asm);
        if (!res.Ok) throw new TestFailure(string.Join(";", res.Errors));
        var cfg = new MachineConfig { Pipeline = pipeline, VramRefreshInterval = 0, RamAccessPs = 0 };
        cfg.Cache.Enabled = false;
        var m = new Machine(cfg); m.Load(res.Image); return m;
    }

    static void InterruptBasic()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = NewMachine(IrqProg, p);
            RunWithKeys(m, (500, 'I'), (1500, 'i'));
            T.True(m.Cpu.Fault == null, "sem falha: " + m.Cpu.Fault);
            T.Eq(2u, T.Mem(m, 0x800), $"duas interrupções atendidas (pipeline={p})");
            T.Eq(3000u, T.Reg(m, 10), "laço principal terminou com o valor certo");
            T.Eq(2L, m.Cpu.Metrics.Interrupts, "métrica");
        }
    }

    static void InterruptDisabled()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = NewMachine(IrqProg.Replace("sw t1, 0(t0)", "nop"), p);
            RunWithKeys(m, (500, 'I'));
            T.Eq(0u, T.Mem(m, 0x800), "interrupção desabilitada não executa a rotina");
        }
    }

    static void InterruptTriggerKey()
    {
        foreach (bool p in new[] { false, true })
        {
            var m = NewMachine(IrqProg, p);
            RunWithKeys(m, (300, 'a'), (400, 'x'), (500, ' '));
            T.Eq(0u, T.Mem(m, 0x800), "outras teclas não disparam");
        }
    }

    static void InterruptNested()
    {
        // ISR longa: segunda tecla chega durante a rotina; precisa ser atendida só depois do MRET
        const string prog = @"
            j main
        .org 0x100
        isr: la t6, cnt
             lw t5, 0(t6)
             addi t5, t5, 1
             sw t5, 0(t6)
             li t5, 400
        w:   addi t5, t5, -1
             bnez t5, w
             mret
        .org 0x200
        main: li t0, 0x9FC20
              li t1, 1
              sw t1, 0(t0)
              li a0, 0
              li a1, 3000
        lp:   addi a0, a0, 1
              bne a0, a1, lp
              ecall
        .org 0x800
        cnt:  .word 0";
        foreach (bool p in new[] { false, true })
        {
            var m = NewMachine(prog, p);
            RunWithKeys(m, (200, 'I'), (400, 'I'));
            T.Eq(2u, T.Mem(m, 0x800), $"as duas teclas são atendidas, sem reentrância (pipeline={p})");
            T.Eq(3000u, T.Reg(m, 10), "programa principal intacto");
        }
    }

    // ---------------------------------------------------------------- pipeline
    static void PipelineIdealCycles()
    {
        var prog = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"addi x{i % 8 + 1}, x0, {i}")) + "\n ecall";
        var m = T.Run(prog, true);
        T.Eq(21L, m.Cpu.Metrics.Instructions, "instruções");
        T.Eq(21L + 4, m.Cpu.Metrics.Cycles, "N + 4 ciclos (enchimento do pipeline)");
    }

    static void PipelineLoadUse()
    {
        string indep = "li s0,0x1000\n lw t0,0(s0)\n addi t1,x0,1\n addi t2,x0,2\n ecall";
        string dep   = "li s0,0x1000\n lw t0,0(s0)\n addi t1,t0,1\n addi t2,x0,2\n ecall";
        var a = T.Run(indep, true); var b = T.Run(dep, true);
        T.Eq(a.Cpu.Metrics.Cycles + 1, b.Cpu.Metrics.Cycles, "load-use = +1 ciclo");
        T.Eq(0L, a.Cpu.Metrics.DataStalls, "sem stall"); T.Eq(1L, b.Cpu.Metrics.DataStalls, "um stall");
    }

    static void PipelineBranchPenalty()
    {
        string notTaken = "li t0,1\n li t1,2\n beq t0,t1,end\n addi a0,x0,1\n addi a1,x0,2\n end: ecall";
        string taken    = "li t0,1\n li t1,1\n beq t0,t1,end\n addi a0,x0,1\n addi a1,x0,2\n end: ecall";
        var nt = T.Run(notTaken, true); var tk = T.Run(taken, true);
        T.Eq(0L, nt.Cpu.Metrics.ControlFlushes, "não tomado: sem flush");
        T.Eq(1L, tk.Cpu.Metrics.ControlFlushes, "tomado: um flush");
        // tomado executa 2 instruções a menos (as puladas) mas paga 2 bolhas: ciclos iguais ao caso não tomado menos 2 instr + 2 bolhas
        T.Eq(nt.Cpu.Metrics.Cycles - 2 + 2, tk.Cpu.Metrics.Cycles, "penalidade de 2 ciclos");
    }

    static void PipelineForwarding()
    {
        var m = T.Run("addi t0,x0,1\n add t1,t0,t0\n add t2,t1,t0\n add t3,t2,t1\n add t4,t3,t2\n ecall", true);
        T.Eq(0L, m.Cpu.Metrics.DataStalls, "sem stalls");
        T.Eq(1u, T.Reg(m, 5), "t0"); T.Eq(2u, T.Reg(m, 6), "t1"); T.Eq(3u, T.Reg(m, 7), "t2");
        T.Eq(5u, T.Reg(m, 28), "t3"); T.Eq(8u, T.Reg(m, 29), "t4");
    }

    static void PipelineFaster()
    {
        string src = File.ReadAllText(FindProgram("teste_cache.asm"));
        var res = Assembler.Assemble(src);
        T.True(res.Ok, "programa de teste de cache deve montar: " + string.Join(";", res.Errors));
        var single = T.RunImage(res.Image, false, true, false);
        var pipe = T.RunImage(res.Image, true, true, false);
        T.Eq(single.Cpu.Metrics.Instructions, pipe.Cpu.Metrics.Instructions, "mesmo número de instruções");
        T.True(pipe.Cpu.Metrics.TimePs < single.Cpu.Metrics.TimePs, "pipeline deve ser mais rápido (tempo modelado)");
        T.Eq(single.Vram.PeekWord(0), pipe.Vram.PeekWord(0), "mesmo resultado");
    }

    // ---------------------------------------------------------------- montador
    static void AssemblerFeatures()
    {
        var m = T.Run(@"
            .equ BASE, 0x1000
            li a0, 100000          # grande: lui+addi
            li a1, -5
            li a2, BASE+8
            li a3, 0xFFFFF800      # só bits altos e sinal
            la a4, here
            mv a5, a0
            not a6, a1
            neg a7, a1
            seqz s0, x0
            snez s1, a0
            nop
        here: ecall");
        T.Eq(100000u, T.Reg(m, 10), "li grande");
        T.Eq(unchecked((uint)-5), T.Reg(m, 11), "li negativo");
        T.Eq(0x1008u, T.Reg(m, 12), "expressão com .equ");
        T.Eq(0xFFFFF800u, T.Reg(m, 13), "li 0xFFFFF800");
        T.Eq(0x3Cu, T.Reg(m, 14), "la aponta para o label (endereço 0x3C: li grande ocupa 8 bytes)");
        T.Eq(100000u, T.Reg(m, 15), "mv");
        T.Eq(4u, T.Reg(m, 16), "not");
        T.Eq(5u, T.Reg(m, 17), "neg");
        T.Eq(1u, T.Reg(m, 8), "seqz"); T.Eq(1u, T.Reg(m, 9), "snez");
    }

    static void AssemblerErrors()
    {
        T.True(!Assembler.Assemble("foo x1, x2").Ok, "mnemônico desconhecido");
        T.True(!Assembler.Assemble("addi x1, x2, 5000").Ok, "imediato grande");
        T.True(!Assembler.Assemble("add x1, x2").Ok, "faltam operandos");
        T.True(!Assembler.Assemble("j nowhere").Ok, "label inexistente");
        T.True(!Assembler.Assemble("a: nop\na: nop").Ok, "label duplicado");
        T.True(!Assembler.Assemble("ldinc a0, 4(a1)").Ok, "ldinc com deslocamento");
        T.True(!Assembler.Assemble("addi x99, x0, 1").Ok, "registrador inexistente");
        T.True(Assembler.Assemble("addi x1, x0, 5 # ok\n; comentário\n// outro").Ok, "comentários");
    }

    // ---------------------------------------------------------------- programa completo
    public static string FindProgram(string name)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string p = Path.Combine(dir, "programs", name);
            if (File.Exists(p)) return p;
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        throw new FileNotFoundException(name);
    }

    static void FullProgram(bool pipeline)
    {
        var res = Assembler.Assemble(File.ReadAllText(FindProgram("teste_completo.asm")));
        T.True(res.Ok, string.Join(";", res.Errors));
        foreach (bool cache in new[] { false, true })
        {
            var m = T.RunImage(res.Image, pipeline, cache, false);
            T.True(m.Cpu.Fault == null, "falha: " + m.Cpu.Fault);
            uint arr = res.Labels["array"], results = res.Labels["results"];
            var sorted = new uint[] { 3, 7, 9, 15, 21, 30, 42, 54, 68, 93 };
            for (int i = 0; i < 10; i++) T.Eq(sorted[i], T.Mem(m, arr + (uint)(4 * i)), $"vetor[{i}] (cache={cache})");
            T.Eq(0u, T.Mem(m, res.Labels["ldinc_ok"]), "LDINC avançou o ponteiro");
            var expected = new uint[] { 0xF, 0xFFF, 0xFF0, unchecked((uint)(0xFF - 0xF0F)), 0xFF0, 0xF0, unchecked((uint)-8), 0xF, 1, 0, 0xF, 0x7FF, ~0xFFu, 1, 1, 8 };
            for (int i = 0; i < expected.Length; i++) T.Eq(expected[i], T.Mem(m, results + (uint)(4 * i)), $"results[{i}]");
            string screen = VramDisplay.Render(m.Vram);
            T.True(screen.Contains("  3   7   9  15  21  30  42  54  68  93"), "vetor ordenado na VRAM");
            T.True(screen.Contains("Soma via LDINC =    342"), "soma na VRAM");
            T.True(screen.Contains("avancou 4*N:   OK"), "verificação LDINC na VRAM");
            T.Eq("FIM\n", m.Peripherals.UartOutput.ToString(), "UART");
        }
    }

    // ---------------------------------------------------------------- fuzz diferencial
    static byte[] RandomProgram(Random r, bool withIrq, out int dataWords)
    {
        var w = new List<uint>();
        uint E(Op op, int rd = 0, int rs1 = 0, int rs2 = 0, int imm = 0) => Encoder.Encode(op, rd, rs1, rs2, imm);
        void Li(int rd, uint v)
        {
            int lo = ((int)v << 20) >> 20;
            w.Add(E(Op.Lui, rd, imm: (int)((v - (uint)lo) & 0xFFFFF000)));
            w.Add(E(Op.Addi, rd, rd, imm: lo));
        }
        var image = new byte[0x2000];
        void Place(int addr, uint word) { for (int k = 0; k < 4; k++) image[addr + k] = (byte)(word >> (8 * k)); }

        // vetor de interrupção em 0x100 (usa só x30/x31); contador em 0x1F00
        Place(0, E(Op.Jal, 0, imm: 0x200));
        // monta ISR de forma explícita: t6 = 0x1F00 ; lw t5,0(t6); addi t5,t5,1; sw t5,0(t6); mret
        var isrw = new List<uint>
        {
            E(Op.Lui, 31, imm: 0x2000), E(Op.Addi, 31, 31, imm: -256),   // 0x2000 - 0x100 = 0x1F00
            E(Op.Lw, 30, 31, imm: 0), E(Op.Addi, 30, 30, imm: 1), E(Op.Sw, 0, 31, 30, 0), Opcodes.MretWord
        };
        for (int i = 0; i < isrw.Count; i++) Place(0x100 + 4 * i, isrw[i]);

        // registradores de dados: x1..x15 ; x20 = base de dados (0x1000) ; x21 = ponteiro do LDINC (0x1800)
        if (withIrq) { Li(5, 0x9FC20); w.Add(E(Op.Addi, 6, 0, imm: 1)); w.Add(E(Op.Sw, 0, 5, 6, 0)); }
        for (int rI = 1; rI <= 15; rI++) Li(rI, (uint)r.Next() ^ (uint)(r.Next() << 1));
        Li(20, 0x1000); Li(21, 0x1800);
        // dados iniciais aleatórios
        dataWords = 0x200;
        for (int i = 0; i < 0x200; i++) Place(0x1000 + 4 * i, (uint)r.Next() ^ (uint)(r.Next() << 1));

        int ldincs = 0;
        int count = 80 + r.Next(60);
        var aluR = new[] { Op.Add, Op.Sub, Op.Sll, Op.Slt, Op.Sltu, Op.Xor, Op.Srl, Op.Sra, Op.Or, Op.And };
        var aluI = new[] { Op.Addi, Op.Slti, Op.Sltiu, Op.Xori, Op.Ori, Op.Andi };
        var shI = new[] { Op.Slli, Op.Srli, Op.Srai };
        var br = new[] { Op.Beq, Op.Bne, Op.Blt, Op.Bge, Op.Bltu, Op.Bgeu };
        int R() => r.Next(1, 16);
        for (int i = 0; i < count; i++)
        {
            switch (r.Next(14))
            {
                case 0: case 1: case 2: w.Add(E(aluR[r.Next(aluR.Length)], R(), R(), R())); break;
                case 3: case 4: w.Add(E(aluI[r.Next(aluI.Length)], R(), R(), imm: r.Next(-2048, 2048))); break;
                case 5: w.Add(E(shI[r.Next(shI.Length)], R(), R(), imm: r.Next(32))); break;
                case 6: w.Add(E(Op.Lui, R(), imm: (int)((uint)r.Next() & 0xFFFFF000))); break;
                case 7: w.Add(E(Op.Auipc, R(), imm: (int)((uint)r.Next() & 0xFFFFF000))); break;
                case 8: // load
                    {
                        var (op, align) = new[] { (Op.Lw, 4), (Op.Lh, 2), (Op.Lhu, 2), (Op.Lb, 1), (Op.Lbu, 1) }[r.Next(5)];
                        w.Add(E(op, R(), 20, imm: r.Next(0, 0x200 / align) * align)); break;
                    }
                case 9: // store (com carga logo depois, para estressar load-use)
                    {
                        var (op, align) = new[] { (Op.Sw, 4), (Op.Sh, 2), (Op.Sb, 1) }[r.Next(3)];
                        w.Add(E(op, 0, 20, R(), r.Next(0, 0x200 / align) * align)); break;
                    }
                case 10:
                    if (ldincs < 100) { ldincs++; w.Add(E(Op.Ldinc, R(), 21)); }
                    else w.Add(E(Op.Add, R(), R(), R()));
                    break;
                case 11: case 12: // desvio para frente, pulando 1..3 instruções
                    {
                        int skip = r.Next(1, 4);
                        w.Add(E(br[r.Next(br.Length)], 0, R(), R(), 4 * (skip + 1)));
                        for (int k = 0; k < skip; k++) w.Add(E(aluR[r.Next(aluR.Length)], R(), R(), R()));
                        break;
                    }
                default: // jal para frente com link
                    {
                        int skip = r.Next(1, 3);
                        w.Add(E(Op.Jal, R(), imm: 4 * (skip + 1)));
                        for (int k = 0; k < skip; k++) w.Add(E(aluI[r.Next(aluI.Length)], R(), R(), imm: r.Next(-100, 100)));
                        break;
                    }
            }
        }
        for (int k = 0; k < 4; k++) w.Add(E(Op.Addi));
        w.Add(Opcodes.EcallWord);
        for (int i = 0; i < w.Count; i++) Place(0x200 + 4 * i, w[i]);
        if (0x200 + 4 * w.Count > 0x1000) throw new InvalidOperationException("programa aleatório grande demais");
        return image;
    }

    static string Snapshot(Machine m, bool includeIsrRegs)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 32; i++)
        {
            if (!includeIsrRegs && (i == 30 || i == 31)) continue;
            sb.Append(T.Reg(m, i).ToString("X8")).Append(' ');
        }
        for (uint a = 0x1000; a < 0x1800 + 0x400; a += 4) sb.Append(T.Mem(m, a).ToString("X")).Append(',');
        return sb.ToString();
    }

    static void FuzzDifferential()
    {
        for (int seed = 0; seed < 300; seed++)
        {
            var img = RandomProgram(new Random(seed), false, out _);
            string? reference = null; long instr = -1;
            foreach (var (p, c, ways, pol) in new[]
            {
                (false, false, 4, ReplacementPolicy.Lru), (false, true, 4, ReplacementPolicy.Lru), (false, true, 1, ReplacementPolicy.Fifo),
                (true, false, 4, ReplacementPolicy.Lru), (true, true, 4, ReplacementPolicy.Lru), (true, true, 2, ReplacementPolicy.Fifo)
            })
            {
                var m = T.RunImage(img, p, c, false, tweak: cfg => { cfg.Cache.Ways = ways; cfg.Cache.Policy = pol; });
                T.True(m.Halted && m.Cpu.Fault == null, $"seed {seed} (pipeline={p}, cache={c}): falha {m.Cpu.Fault}");
                string snap = Snapshot(m, true);
                reference ??= snap; instr = instr < 0 ? m.Cpu.Metrics.Instructions : instr;
                T.True(snap == reference, $"seed {seed}: estado final difere (pipeline={p}, cache={c}, ways={ways}, {pol})");
                T.Eq(instr, m.Cpu.Metrics.Instructions, $"seed {seed}: contagem de instruções (pipeline={p})");
            }
        }
    }

    static void FuzzWithInterrupts()
    {
        for (int seed = 1000; seed < 1150; seed++)
        {
            var rnd = new Random(seed);
            var img = RandomProgram(rnd, true, out _);
            long at = rnd.Next(40, 120);          // depois da inicialização, durante o corpo aleatório
            string? reference = null;
            foreach (var (p, c) in new[] { (false, false), (false, true), (true, false), (true, true) })
            {
                var cfg = new MachineConfig { Pipeline = p, VramRefreshInterval = 0 };
                cfg.Cache.Enabled = c;
                var m = new Machine(cfg); m.Load(img);
                bool sent = false;
                while (!m.Halted)
                {
                    m.Step();
                    if (!sent && m.Cpu.Metrics.Instructions >= at) { m.Peripherals.KeyPressed('I'); sent = true; }
                }
                T.True(m.Cpu.Fault == null, $"seed {seed}: falha {m.Cpu.Fault}");
                T.Eq(1u, T.Mem(m, 0x1F00), $"seed {seed}: exatamente 1 interrupção atendida (pipeline={p})");
                string snap = Snapshot(m, false);
                reference ??= snap;
                T.True(snap == reference, $"seed {seed}: estado difere com interrupção (pipeline={p}, cache={c})");
            }
        }
    }
}
