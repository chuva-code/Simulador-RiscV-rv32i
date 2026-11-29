namespace RiscVSim.Core;

/// <summary>Sinais de controle gerados a partir da instrução decodificada.</summary>
public struct Control
{
    public bool RegWrite, MemRead, MemWrite, AluSrcImm, Branch, Jal, Jalr, Lui, Auipc;
    /// <summary>LDINC: segunda escrita no banco de registradores (rs1 = rs1 + 4).</summary>
    public bool PostInc;
    public bool Halt, Mret, Illegal;
    public int MemSize;
    public bool MemUnsigned;
}

public static class ControlUnit
{
    public static Control Generate(in Instruction i)
    {
        var c = new Control();
        switch (i.Op)
        {
            case Op.Add: case Op.Sub: case Op.Sll: case Op.Slt: case Op.Sltu:
            case Op.Xor: case Op.Srl: case Op.Sra: case Op.Or: case Op.And:
                c.RegWrite = true; break;
            case Op.Addi: case Op.Slti: case Op.Sltiu: case Op.Xori: case Op.Ori: case Op.Andi:
            case Op.Slli: case Op.Srli: case Op.Srai:
                c.RegWrite = true; c.AluSrcImm = true; break;
            case Op.Lui: c.RegWrite = true; c.Lui = true; break;
            case Op.Auipc: c.RegWrite = true; c.Auipc = true; break;
            case Op.Jal: c.RegWrite = true; c.Jal = true; break;
            case Op.Jalr: c.RegWrite = true; c.Jalr = true; c.AluSrcImm = true; break;
            case Op.Beq: case Op.Bne: case Op.Blt: case Op.Bge: case Op.Bltu: case Op.Bgeu:
                c.Branch = true; break;
            case Op.Lb: c.RegWrite = c.MemRead = c.AluSrcImm = true; c.MemSize = 1; break;
            case Op.Lbu: c.RegWrite = c.MemRead = c.AluSrcImm = true; c.MemSize = 1; c.MemUnsigned = true; break;
            case Op.Lh: c.RegWrite = c.MemRead = c.AluSrcImm = true; c.MemSize = 2; break;
            case Op.Lhu: c.RegWrite = c.MemRead = c.AluSrcImm = true; c.MemSize = 2; c.MemUnsigned = true; break;
            case Op.Lw: c.RegWrite = c.MemRead = c.AluSrcImm = true; c.MemSize = 4; break;
            case Op.Sb: c.MemWrite = c.AluSrcImm = true; c.MemSize = 1; break;
            case Op.Sh: c.MemWrite = c.AluSrcImm = true; c.MemSize = 2; break;
            case Op.Sw: c.MemWrite = c.AluSrcImm = true; c.MemSize = 4; break;
            case Op.Ldinc: c.RegWrite = c.MemRead = c.PostInc = true; c.MemSize = 4; break;
            case Op.Ecall: case Op.Ebreak: c.Halt = true; break;
            case Op.Mret: c.Mret = true; break;
            default: c.Illegal = true; break;
        }
        return c;
    }

    public static bool UsesRs1(Op op) => op is not (Op.Lui or Op.Auipc or Op.Jal or Op.Ecall or Op.Ebreak or Op.Mret or Op.Illegal);

    public static bool UsesRs2(Op op) =>
        op is Op.Add or Op.Sub or Op.Sll or Op.Slt or Op.Sltu or Op.Xor or Op.Srl or Op.Sra or Op.Or or Op.And
           or Op.Beq or Op.Bne or Op.Blt or Op.Bge or Op.Bltu or Op.Bgeu or Op.Sb or Op.Sh or Op.Sw;

    /// <summary>Extensão de sinal/zero do dado lido da memória.</summary>
    public static uint ExtendLoad(uint raw, int size, bool unsigned) => size switch
    {
        1 => unsigned ? raw & 0xFF : (uint)(int)(sbyte)(byte)raw,
        2 => unsigned ? raw & 0xFFFF : (uint)(int)(short)(ushort)raw,
        _ => raw
    };
}
