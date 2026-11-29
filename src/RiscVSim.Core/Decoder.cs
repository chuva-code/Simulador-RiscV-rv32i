namespace RiscVSim.Core;

/// <summary>Decodificação: opcode, funct3/funct7, registradores e imediatos com extensão de sinal.</summary>
public static class Decoder
{
    public static Instruction Decode(uint raw)
    {
        uint opcode = raw & 0x7F;
        int rd = (int)((raw >> 7) & 0x1F);
        uint f3 = (raw >> 12) & 0x7;
        int rs1 = (int)((raw >> 15) & 0x1F);
        int rs2 = (int)((raw >> 20) & 0x1F);
        uint f7 = raw >> 25;

        int immI = (int)raw >> 20;
        int immS = (((int)raw >> 25) << 5) | (int)((raw >> 7) & 0x1F);
        int immB = (((int)raw >> 31) << 12) | (int)(((raw >> 7) & 1) << 11)
                 | (int)(((raw >> 25) & 0x3F) << 5) | (int)(((raw >> 8) & 0xF) << 1);
        int immU = (int)(raw & 0xFFFFF000);
        int immJ = (((int)raw >> 31) << 20) | (int)(raw & 0xFF000)
                 | (int)(((raw >> 20) & 1) << 11) | (int)(((raw >> 21) & 0x3FF) << 1);

        Instruction Ill() => new(raw, Op.Illegal, 0, 0, 0, 0);
        Instruction I(Op op) => new(raw, op, rd, rs1, 0, immI);

        switch (opcode)
        {
            case Opcodes.Lui: return new(raw, Op.Lui, rd, 0, 0, immU);
            case Opcodes.Auipc: return new(raw, Op.Auipc, rd, 0, 0, immU);
            case Opcodes.Jal: return new(raw, Op.Jal, rd, 0, 0, immJ);
            case Opcodes.Jalr: return f3 == 0 ? I(Op.Jalr) : Ill();
            case Opcodes.Branch:
                {
                    Op op = f3 switch
                    {
                        0 => Op.Beq, 1 => Op.Bne, 4 => Op.Blt, 5 => Op.Bge, 6 => Op.Bltu, 7 => Op.Bgeu, _ => Op.Illegal
                    };
                    return op == Op.Illegal ? Ill() : new(raw, op, 0, rs1, rs2, immB);
                }
            case Opcodes.Load:
                {
                    Op op = f3 switch { 0 => Op.Lb, 1 => Op.Lh, 2 => Op.Lw, 4 => Op.Lbu, 5 => Op.Lhu, _ => Op.Illegal };
                    return op == Op.Illegal ? Ill() : I(op);
                }
            case Opcodes.Store:
                {
                    Op op = f3 switch { 0 => Op.Sb, 1 => Op.Sh, 2 => Op.Sw, _ => Op.Illegal };
                    return op == Op.Illegal ? Ill() : new(raw, op, 0, rs1, rs2, immS);
                }
            case Opcodes.OpImm:
                switch (f3)
                {
                    case 0: return I(Op.Addi);
                    case 2: return I(Op.Slti);
                    case 3: return I(Op.Sltiu);
                    case 4: return I(Op.Xori);
                    case 6: return I(Op.Ori);
                    case 7: return I(Op.Andi);
                    case 1: return f7 == 0 ? new(raw, Op.Slli, rd, rs1, 0, rs2) : Ill();
                    case 5:
                        if (f7 == 0) return new(raw, Op.Srli, rd, rs1, 0, rs2);
                        if (f7 == 0x20) return new(raw, Op.Srai, rd, rs1, 0, rs2);
                        return Ill();
                }
                return Ill();
            case Opcodes.OpReg:
                {
                    Op op = (f3, f7) switch
                    {
                        (0, 0) => Op.Add, (0, 0x20) => Op.Sub, (1, 0) => Op.Sll, (2, 0) => Op.Slt, (3, 0) => Op.Sltu,
                        (4, 0) => Op.Xor, (5, 0) => Op.Srl, (5, 0x20) => Op.Sra, (6, 0) => Op.Or, (7, 0) => Op.And,
                        _ => Op.Illegal
                    };
                    return op == Op.Illegal ? Ill() : new(raw, op, rd, rs1, rs2, 0);
                }
            case Opcodes.System:
                return raw switch
                {
                    Opcodes.EcallWord => new(raw, Op.Ecall, 0, 0, 0, 0),
                    Opcodes.EbreakWord => new(raw, Op.Ebreak, 0, 0, 0, 0),
                    Opcodes.MretWord => new(raw, Op.Mret, 0, 0, 0, 0),
                    _ => Ill()
                };
            case Opcodes.Custom0:
                return f3 == 0 ? new(raw, Op.Ldinc, rd, rs1, 0, 0) : Ill();
            default:
                return Ill();
        }
    }
}
