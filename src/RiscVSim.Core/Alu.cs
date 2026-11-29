namespace RiscVSim.Core;

/// <summary>ULA: operações aritméticas/lógicas e comparação de desvios.</summary>
public static class Alu
{
    public static uint Execute(Op op, uint a, uint b) => op switch
    {
        Op.Add or Op.Addi => a + b,
        Op.Sub => a - b,
        Op.Sll or Op.Slli => a << (int)(b & 31),
        Op.Slt or Op.Slti => (int)a < (int)b ? 1u : 0u,
        Op.Sltu or Op.Sltiu => a < b ? 1u : 0u,
        Op.Xor or Op.Xori => a ^ b,
        Op.Srl or Op.Srli => a >> (int)(b & 31),
        Op.Sra or Op.Srai => (uint)((int)a >> (int)(b & 31)),
        Op.Or or Op.Ori => a | b,
        Op.And or Op.Andi => a & b,
        _ => throw new InvalidOperationException($"ULA não executa {op}")
    };

    public static bool BranchTaken(Op op, uint a, uint b) => op switch
    {
        Op.Beq => a == b,
        Op.Bne => a != b,
        Op.Blt => (int)a < (int)b,
        Op.Bge => (int)a >= (int)b,
        Op.Bltu => a < b,
        Op.Bgeu => a >= b,
        _ => false
    };
}
