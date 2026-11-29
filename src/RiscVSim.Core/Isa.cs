namespace RiscVSim.Core;

/// <summary>Mnemônicos suportados: RV32I + LDINC (grupo 5) + MRET (retorno de interrupção).</summary>
public enum Op
{
    Illegal,
    Lui, Auipc, Jal, Jalr,
    Beq, Bne, Blt, Bge, Bltu, Bgeu,
    Lb, Lh, Lw, Lbu, Lhu,
    Sb, Sh, Sw,
    Addi, Slti, Sltiu, Xori, Ori, Andi, Slli, Srli, Srai,
    Add, Sub, Sll, Slt, Sltu, Xor, Srl, Sra, Or, And,
    Ldinc,
    Ecall, Ebreak, Mret,
}

/// <summary>Instrução já decodificada. Para Lui/Auipc o Imm já vem deslocado (valor &lt;&lt; 12).</summary>
public readonly record struct Instruction(uint Raw, Op Op, int Rd, int Rs1, int Rs2, int Imm);

public static class Opcodes
{
    public const uint Lui = 0b0110111;
    public const uint Auipc = 0b0010111;
    public const uint Jal = 0b1101111;
    public const uint Jalr = 0b1100111;
    public const uint Branch = 0b1100011;
    public const uint Load = 0b0000011;
    public const uint Store = 0b0100011;
    public const uint OpImm = 0b0010011;
    public const uint OpReg = 0b0110011;
    public const uint System = 0b1110011;
    /// <summary>Faixa "custom-0" reservada pela especificação RISC-V para extensões do usuário (usada pelo LDINC).</summary>
    public const uint Custom0 = 0b0001011;

    public const uint EcallWord = 0x00000073;
    public const uint EbreakWord = 0x00100073;
    public const uint MretWord = 0x30200073;
}

public static class MemoryMap
{
    public const uint RamBase = 0x00000, RamSize = 0x80000;
    public const uint VramBase = 0x80000, VramSize = 0x10000;
    public const uint ReservedBase = 0x90000, ReservedSize = 0xFC00;
    public const uint MmioBase = 0x9FC00, MmioSize = 0x400;

    /// <summary>Endereço do primeiro fetch.</summary>
    public const uint ResetPc = 0x0;
    /// <summary>Trecho pré-definido da RAM onde fica a rotina de interrupção.</summary>
    public const uint IrqVector = 0x100;
    /// <summary>sp inicial (topo da RAM, pilha cresce para baixo).</summary>
    public const uint StackTop = 0x80000;

    public const int VramCols = 80, VramRows = 25;

    // Registradores dos periféricos (offsets a partir de MmioBase)
    public const uint UartTx = 0x00;
    public const uint KbdStatus = 0x10;
    public const uint KbdData = 0x14;
    public const uint IrqCtrl = 0x20;
}

public class SimulatorException : Exception { public SimulatorException(string m) : base(m) { } }
public sealed class BusFaultException : SimulatorException { public BusFaultException(string m) : base(m) { } }
public sealed class MisalignedAccessException : SimulatorException { public MisalignedAccessException(string m) : base(m) { } }
public sealed class IllegalInstructionException : SimulatorException { public IllegalInstructionException(string m) : base(m) { } }
