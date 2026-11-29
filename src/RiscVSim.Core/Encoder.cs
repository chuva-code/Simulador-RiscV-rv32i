namespace RiscVSim.Core;

public enum Fmt { R, I, Shift, Load, Store, B, U, J, Sys, Ldinc }

/// <summary>Codifica instruções (usado pelo montador e pelos testes). Para U-type o Imm já é o valor deslocado.</summary>
public static class Encoder
{
    sealed record Info(Fmt Fmt, uint Opcode, uint F3, uint F7);

    static readonly Dictionary<Op, Info> Table = new()
    {
        [Op.Lui] = new(Fmt.U, Opcodes.Lui, 0, 0),
        [Op.Auipc] = new(Fmt.U, Opcodes.Auipc, 0, 0),
        [Op.Jal] = new(Fmt.J, Opcodes.Jal, 0, 0),
        [Op.Jalr] = new(Fmt.I, Opcodes.Jalr, 0, 0),
        [Op.Beq] = new(Fmt.B, Opcodes.Branch, 0, 0),
        [Op.Bne] = new(Fmt.B, Opcodes.Branch, 1, 0),
        [Op.Blt] = new(Fmt.B, Opcodes.Branch, 4, 0),
        [Op.Bge] = new(Fmt.B, Opcodes.Branch, 5, 0),
        [Op.Bltu] = new(Fmt.B, Opcodes.Branch, 6, 0),
        [Op.Bgeu] = new(Fmt.B, Opcodes.Branch, 7, 0),
        [Op.Lb] = new(Fmt.Load, Opcodes.Load, 0, 0),
        [Op.Lh] = new(Fmt.Load, Opcodes.Load, 1, 0),
        [Op.Lw] = new(Fmt.Load, Opcodes.Load, 2, 0),
        [Op.Lbu] = new(Fmt.Load, Opcodes.Load, 4, 0),
        [Op.Lhu] = new(Fmt.Load, Opcodes.Load, 5, 0),
        [Op.Sb] = new(Fmt.Store, Opcodes.Store, 0, 0),
        [Op.Sh] = new(Fmt.Store, Opcodes.Store, 1, 0),
        [Op.Sw] = new(Fmt.Store, Opcodes.Store, 2, 0),
        [Op.Addi] = new(Fmt.I, Opcodes.OpImm, 0, 0),
        [Op.Slti] = new(Fmt.I, Opcodes.OpImm, 2, 0),
        [Op.Sltiu] = new(Fmt.I, Opcodes.OpImm, 3, 0),
        [Op.Xori] = new(Fmt.I, Opcodes.OpImm, 4, 0),
        [Op.Ori] = new(Fmt.I, Opcodes.OpImm, 6, 0),
        [Op.Andi] = new(Fmt.I, Opcodes.OpImm, 7, 0),
        [Op.Slli] = new(Fmt.Shift, Opcodes.OpImm, 1, 0),
        [Op.Srli] = new(Fmt.Shift, Opcodes.OpImm, 5, 0),
        [Op.Srai] = new(Fmt.Shift, Opcodes.OpImm, 5, 0x20),
        [Op.Add] = new(Fmt.R, Opcodes.OpReg, 0, 0),
        [Op.Sub] = new(Fmt.R, Opcodes.OpReg, 0, 0x20),
        [Op.Sll] = new(Fmt.R, Opcodes.OpReg, 1, 0),
        [Op.Slt] = new(Fmt.R, Opcodes.OpReg, 2, 0),
        [Op.Sltu] = new(Fmt.R, Opcodes.OpReg, 3, 0),
        [Op.Xor] = new(Fmt.R, Opcodes.OpReg, 4, 0),
        [Op.Srl] = new(Fmt.R, Opcodes.OpReg, 5, 0),
        [Op.Sra] = new(Fmt.R, Opcodes.OpReg, 5, 0x20),
        [Op.Or] = new(Fmt.R, Opcodes.OpReg, 6, 0),
        [Op.And] = new(Fmt.R, Opcodes.OpReg, 7, 0),
        [Op.Ldinc] = new(Fmt.Ldinc, Opcodes.Custom0, 0, 0),
        [Op.Ecall] = new(Fmt.Sys, Opcodes.System, 0, 0),
        [Op.Ebreak] = new(Fmt.Sys, Opcodes.System, 0, 0),
        [Op.Mret] = new(Fmt.Sys, Opcodes.System, 0, 0),
    };

    public static bool TryFormat(Op op, out Fmt fmt)
    {
        if (Table.TryGetValue(op, out var i)) { fmt = i.Fmt; return true; }
        fmt = default; return false;
    }

    public static uint Encode(Op op, int rd = 0, int rs1 = 0, int rs2 = 0, int imm = 0)
    {
        if (!Table.TryGetValue(op, out var t)) throw new ArgumentException($"Op sem codificação: {op}");
        uint d = (uint)rd & 0x1F, a = (uint)rs1 & 0x1F, b = (uint)rs2 & 0x1F, i = (uint)imm;
        switch (t.Fmt)
        {
            case Fmt.R: return (t.F7 << 25) | (b << 20) | (a << 15) | (t.F3 << 12) | (d << 7) | t.Opcode;
            case Fmt.I:
            case Fmt.Load: return ((i & 0xFFF) << 20) | (a << 15) | (t.F3 << 12) | (d << 7) | t.Opcode;
            case Fmt.Shift: return (t.F7 << 25) | ((i & 0x1F) << 20) | (a << 15) | (t.F3 << 12) | (d << 7) | t.Opcode;
            case Fmt.Store:
                return (((i >> 5) & 0x7F) << 25) | (b << 20) | (a << 15) | (t.F3 << 12) | ((i & 0x1F) << 7) | t.Opcode;
            case Fmt.B:
                return (((i >> 12) & 1) << 31) | (((i >> 5) & 0x3F) << 25) | (b << 20) | (a << 15) | (t.F3 << 12)
                     | (((i >> 1) & 0xF) << 8) | (((i >> 11) & 1) << 7) | t.Opcode;
            case Fmt.U: return (i & 0xFFFFF000) | (d << 7) | t.Opcode;
            case Fmt.J:
                return (((i >> 20) & 1) << 31) | (((i >> 1) & 0x3FF) << 21) | (((i >> 11) & 1) << 20)
                     | (((i >> 12) & 0xFF) << 12) | (d << 7) | t.Opcode;
            case Fmt.Ldinc: return (a << 15) | (t.F3 << 12) | (d << 7) | t.Opcode;
            case Fmt.Sys:
                return op switch { Op.Ecall => Opcodes.EcallWord, Op.Ebreak => Opcodes.EbreakWord, _ => Opcodes.MretWord };
        }
        throw new InvalidOperationException();
    }
}
