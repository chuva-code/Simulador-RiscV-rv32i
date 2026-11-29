namespace RiscVSim.Core;

public static class Disassembler
{
    static string R(int i) => RegisterFile.AbiNames[i];

    public static string Disassemble(uint raw, uint pc = 0)
    {
        var i = Decoder.Decode(raw);
        string T(int off) => $"0x{pc + (uint)off:X}";
        return i.Op switch
        {
            Op.Illegal => $".word 0x{raw:X8}",
            Op.Lui => $"lui {R(i.Rd)}, 0x{(uint)i.Imm >> 12:X}",
            Op.Auipc => $"auipc {R(i.Rd)}, 0x{(uint)i.Imm >> 12:X}",
            Op.Jal => $"jal {R(i.Rd)}, {T(i.Imm)}",
            Op.Jalr => $"jalr {R(i.Rd)}, {i.Imm}({R(i.Rs1)})",
            Op.Beq or Op.Bne or Op.Blt or Op.Bge or Op.Bltu or Op.Bgeu =>
                $"{Name(i.Op)} {R(i.Rs1)}, {R(i.Rs2)}, {T(i.Imm)}",
            Op.Lb or Op.Lh or Op.Lw or Op.Lbu or Op.Lhu => $"{Name(i.Op)} {R(i.Rd)}, {i.Imm}({R(i.Rs1)})",
            Op.Sb or Op.Sh or Op.Sw => $"{Name(i.Op)} {R(i.Rs2)}, {i.Imm}({R(i.Rs1)})",
            Op.Addi or Op.Slti or Op.Sltiu or Op.Xori or Op.Ori or Op.Andi or Op.Slli or Op.Srli or Op.Srai =>
                $"{Name(i.Op)} {R(i.Rd)}, {R(i.Rs1)}, {i.Imm}",
            Op.Ldinc => $"ldinc {R(i.Rd)}, ({R(i.Rs1)})",
            Op.Ecall or Op.Ebreak or Op.Mret => Name(i.Op),
            _ => $"{Name(i.Op)} {R(i.Rd)}, {R(i.Rs1)}, {R(i.Rs2)}",
        };
    }

    public static string Name(Op op) => op.ToString().ToLowerInvariant();
}
