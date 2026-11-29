using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RiscVSim.Core;

public sealed class AssemblyResult
{
    public byte[] Image { get; set; } = Array.Empty<byte>();
    public Dictionary<string, uint> Labels { get; } = new();
    /// <summary>Endereço da instrução → número da linha no código-fonte (1-based).</summary>
    public Dictionary<uint, int> AddressToLine { get; } = new();
    public List<string> Errors { get; } = new();
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Montador RV32I com labels, pseudo-instruções comuns (li, la, mv, j, ret, beqz...), e a instrução LDINC.
/// Diretivas: .org .word .byte .string/.asciz/.ascii .space .align .equ
/// </summary>
public static class Assembler
{
    sealed class AsmError : Exception { public AsmError(string m) : base(m) { } }
    sealed class Item { public int Line; public string Mn = ""; public List<string> Args = new(); public uint Addr; public int Size; }

    static readonly Dictionary<string, int> RegNames = BuildRegs();
    static readonly Dictionary<string, Op> RealOps = Enum.GetValues<Op>()
        .Where(o => o != Op.Illegal).ToDictionary(o => o.ToString().ToLowerInvariant());
    static readonly Regex LabelRx = new(@"^\s*([A-Za-z_.][A-Za-z0-9_.]*)\s*:", RegexOptions.Compiled);
    static readonly Regex MemRx = new(@"^\s*(.*?)\s*\(\s*([A-Za-z0-9]+)\s*\)\s*$", RegexOptions.Compiled);

    static Dictionary<string, int> BuildRegs()
    {
        var d = new Dictionary<string, int>();
        for (int i = 0; i < 32; i++) { d[$"x{i}"] = i; d[RegisterFile.AbiNames[i]] = i; }
        d["fp"] = 8;
        return d;
    }

    static string StripComment(string line)
    {
        bool inStr = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"' && (i == 0 || line[i - 1] != '\\')) inStr = !inStr;
            if (inStr) continue;
            if (ch == '#' || ch == ';') return line[..i];
            if (ch == '/' && i + 1 < line.Length && line[i + 1] == '/') return line[..i];
        }
        return line;
    }

    // ---------- expressões: termos numéricos/símbolos separados por + ou - ----------
    static bool TryEval(string s, Dictionary<string, long> consts, Dictionary<string, uint>? labels, out long value)
    {
        value = 0; s = s.Trim();
        if (s.Length == 0) return false;
        int pos = 0; long total = 0; int sign = 1; bool first = true;
        while (pos < s.Length)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            if (pos < s.Length && (s[pos] == '+' || s[pos] == '-'))
            {
                sign = s[pos] == '-' ? -1 : 1; pos++;
                while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
            }
            else if (!first) return false;
            int start = pos;
            if (pos < s.Length && s[pos] == '\'')
            {
                int end = s.IndexOf('\'', pos + 1);
                if (end < 0) return false;
                string body = s.Substring(pos + 1, end - pos - 1);
                char c = body == "\\n" ? '\n' : body == "\\t" ? '\t' : body == "\\0" ? '\0' : body.Length == 1 ? body[0] : '\0';
                if (body.Length != 1 && body is not ("\\n" or "\\t" or "\\0")) return false;
                total += sign * c; pos = end + 1;
            }
            else
            {
                while (pos < s.Length && (char.IsLetterOrDigit(s[pos]) || s[pos] == '_' || s[pos] == '.')) pos++;
                string tok = s[start..pos];
                if (tok.Length == 0) return false;
                long v;
                if (char.IsDigit(tok[0]))
                {
                    if (tok.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { if (!long.TryParse(tok[2..], NumberStyles.HexNumber, null, out v)) return false; }
                    else if (tok.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) { try { v = Convert.ToInt64(tok[2..], 2); } catch { return false; } }
                    else if (!long.TryParse(tok, out v)) return false;
                }
                else if (consts.TryGetValue(tok, out v)) { }
                else if (labels != null && labels.TryGetValue(tok, out uint lv)) v = lv;
                else return false;
                total += sign * v;
            }
            sign = 1; first = false;
        }
        value = total; return true;
    }

    static int Reg(string s)
    {
        if (RegNames.TryGetValue(s.Trim().ToLowerInvariant(), out int r)) return r;
        throw new AsmError($"registrador inválido '{s}'");
    }

    static bool Fits12(long v) => v >= -2048 && v <= 2047;

    // ---------- API ----------
    public static AssemblyResult Assemble(string source)
    {
        var res = new AssemblyResult();
        var consts = new Dictionary<string, long>();
        var items = new List<Item>();
        var buf = new byte[MemoryMap.RamSize];
        int maxAddr = 0;
        uint pc = 0;
        var lines = source.Replace("\r", "").Split('\n');

        void Err(int line, string m) => res.Errors.Add($"linha {line}: {m}");

        // ===== passo 1: endereços, labels, tamanhos =====
        for (int ln = 1; ln <= lines.Length; ln++)
        {
            try
            {
                string text = StripComment(lines[ln - 1]).Trim();
                while (true)
                {
                    var m = LabelRx.Match(text);
                    if (!m.Success) break;
                    string name = m.Groups[1].Value;
                    if (res.Labels.ContainsKey(name)) throw new AsmError($"label '{name}' repetido");
                    res.Labels[name] = pc;
                    text = text[m.Length..].Trim();
                }
                if (text.Length == 0) continue;
                int sp = text.IndexOfAny(new[] { ' ', '\t' });
                string mn = (sp < 0 ? text : text[..sp]).ToLowerInvariant();
                string rest = sp < 0 ? "" : text[sp..].Trim();
                var item = new Item { Line = ln, Mn = mn, Addr = pc };
                if (mn is ".string" or ".asciz" or ".ascii") item.Args.Add(rest);
                else if (rest.Length > 0) item.Args.AddRange(rest.Split(',').Select(a => a.Trim()));

                switch (mn)
                {
                    case ".text": case ".data": case ".globl": case ".global": continue;
                    case ".org":
                        if (!TryEval(item.Args[0], consts, null, out long org)) throw new AsmError(".org precisa de valor constante");
                        pc = (uint)org; continue;
                    case ".equ": case ".set":
                        if (item.Args.Count != 2 || !TryEval(item.Args[1], consts, null, out long cv)) throw new AsmError(".equ nome, valor");
                        consts[item.Args[0]] = cv; continue;
                    case ".align":
                        {
                            if (!TryEval(item.Args[0], consts, null, out long n)) throw new AsmError(".align precisa de valor constante");
                            uint al = 1u << (int)n; pc = (pc + al - 1) & ~(al - 1); continue;
                        }
                    case ".space":
                        if (!TryEval(item.Args[0], consts, null, out long sz)) throw new AsmError(".space precisa de valor constante");
                        item.Size = (int)sz; break;
                    case ".word": item.Size = 4 * item.Args.Count; break;
                    case ".byte": item.Size = item.Args.Count; break;
                    case ".string": case ".asciz": item.Size = ParseString(item.Args[0]).Length + 1; break;
                    case ".ascii": item.Size = ParseString(item.Args[0]).Length; break;
                    default:
                        if (pc % 4 != 0) throw new AsmError("instrução em endereço não alinhado a 4 bytes");
                        item.Size = mn switch
                        {
                            "la" => 8,
                            "li" => item.Args.Count == 2 && TryEval(item.Args[1], consts, null, out long lv) && Fits12(lv) ? 4 : 8,
                            _ => 4
                        };
                        break;
                }
                items.Add(item);
                pc += (uint)item.Size;
            }
            catch (AsmError e) { Err(ln, e.Message); }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
            { Err(ln, "operandos insuficientes"); }
        }

        // ===== passo 2: codificação =====
        void Put(uint addr, byte b)
        {
            if (addr >= MemoryMap.RamSize) throw new AsmError($"endereço 0x{addr:X} fora da RAM");
            buf[addr] = b; if ((int)addr + 1 > maxAddr) maxAddr = (int)addr + 1;
        }
        void Put32(uint addr, uint w) { for (int k = 0; k < 4; k++) Put(addr + (uint)k, (byte)(w >> (8 * k))); }

        foreach (var it in items)
        {
            try
            {
                long Ev(string s)
                {
                    if (!TryEval(s, consts, res.Labels, out long v)) throw new AsmError($"valor/símbolo desconhecido '{s}'");
                    return v;
                }
                if (it.Mn.StartsWith('.'))
                {
                    uint a = it.Addr;
                    switch (it.Mn)
                    {
                        case ".word": foreach (var x in it.Args) { Put32(a, (uint)Ev(x)); a += 4; } break;
                        case ".byte": foreach (var x in it.Args) Put(a++, (byte)Ev(x)); break;
                        case ".string": case ".asciz": foreach (var b in ParseString(it.Args[0])) Put(a++, b); Put(a, 0); break;
                        case ".ascii": foreach (var b in ParseString(it.Args[0])) Put(a++, b); break;
                        case ".space": for (int k = 0; k < it.Size; k++) Put(a++, 0); break;
                    }
                    continue;
                }
                var words = EncodeInstruction(it, Ev, res.Labels);
                for (int k = 0; k < words.Count; k++)
                {
                    Put32(it.Addr + (uint)(4 * k), words[k]);
                    res.AddressToLine[it.Addr + (uint)(4 * k)] = it.Line;
                }
            }
            catch (AsmError e) { Err(it.Line, e.Message); }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
            { Err(it.Line, "operandos insuficientes"); }
        }

        int len = (maxAddr + 3) & ~3;
        res.Image = buf[..len];
        return res;
    }

    static byte[] ParseString(string s)
    {
        s = s.Trim();
        if (s.Length < 2 || s[0] != '"' || s[^1] != '"') throw new AsmError("string precisa estar entre aspas");
        var sb = new List<byte>();
        for (int i = 1; i < s.Length - 1; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length - 1)
            {
                char n = s[++i];
                c = n switch { 'n' => '\n', 't' => '\t', '0' => '\0', '"' => '"', '\\' => '\\', _ => n };
            }
            sb.Add((byte)c);
        }
        return sb.ToArray();
    }

    static (string imm, int reg) ParseMem(string s)
    {
        var m = MemRx.Match(s);
        if (!m.Success) throw new AsmError($"operando de memória inválido '{s}' (esperado imm(reg))");
        return (m.Groups[1].Value.Length == 0 ? "0" : m.Groups[1].Value, Reg(m.Groups[2].Value));
    }

    static List<uint> EncodeInstruction(Item it, Func<string, long> ev, Dictionary<string, uint> labels)
    {
        var a = it.Args; string mn = it.Mn;
        var w = new List<uint>();
        uint E(Op op, int rd = 0, int rs1 = 0, int rs2 = 0, int imm = 0) => Encoder.Encode(op, rd, rs1, rs2, imm);
        void Need(int n) { if (a.Count != n) throw new AsmError($"'{mn}' espera {n} operando(s)"); }
        int Imm12(string s)
        {
            long v = ev(s);
            if (!Fits12(v)) throw new AsmError($"imediato {v} não cabe em 12 bits");
            return (int)v;
        }
        int BranchOff(string s)
        {
            long off = ev(s) - it.Addr;
            if ((off & 1) != 0 || off < -4096 || off > 4094) throw new AsmError("alvo do desvio fora de alcance");
            return (int)off;
        }
        int JalOff(string s)
        {
            long off = ev(s) - it.Addr;
            if ((off & 1) != 0 || off < -(1 << 20) || off >= (1 << 20)) throw new AsmError("alvo do salto fora de alcance");
            return (int)off;
        }
        void LuiAddi(int rd, long v32)
        {
            int v = (int)v32;
            int lo = (v << 20) >> 20;
            w.Add(E(Op.Lui, rd, imm: (int)((uint)(v - lo) & 0xFFFFF000)));
            w.Add(E(Op.Addi, rd, rd, imm: lo));
        }

        switch (mn)
        {
            // ---- pseudo-instruções ----
            case "nop": Need(0); w.Add(E(Op.Addi)); return w;
            case "li":
                {
                    Need(2); int rd = Reg(a[0]); long v = ev(a[1]);
                    if (it.Size == 4) { if (!Fits12(v)) throw new AsmError("li: valor não cabe em 12 bits"); w.Add(E(Op.Addi, rd, 0, imm: (int)v)); }
                    else LuiAddi(rd, v);
                    return w;
                }
            case "la": Need(2); LuiAddi(Reg(a[0]), ev(a[1])); return w;
            case "mv": Need(2); w.Add(E(Op.Addi, Reg(a[0]), Reg(a[1]))); return w;
            case "not": Need(2); w.Add(E(Op.Xori, Reg(a[0]), Reg(a[1]), imm: -1)); return w;
            case "neg": Need(2); w.Add(E(Op.Sub, Reg(a[0]), 0, Reg(a[1]))); return w;
            case "seqz": Need(2); w.Add(E(Op.Sltiu, Reg(a[0]), Reg(a[1]), imm: 1)); return w;
            case "snez": Need(2); w.Add(E(Op.Sltu, Reg(a[0]), 0, Reg(a[1]))); return w;
            case "j": Need(1); w.Add(E(Op.Jal, 0, imm: JalOff(a[0]))); return w;
            case "call": Need(1); w.Add(E(Op.Jal, 1, imm: JalOff(a[0]))); return w;
            case "jr": Need(1); w.Add(E(Op.Jalr, 0, Reg(a[0]))); return w;
            case "ret": Need(0); w.Add(E(Op.Jalr, 0, 1)); return w;
            case "beqz": Need(2); w.Add(E(Op.Beq, 0, Reg(a[0]), 0, BranchOff(a[1]))); return w;
            case "bnez": Need(2); w.Add(E(Op.Bne, 0, Reg(a[0]), 0, BranchOff(a[1]))); return w;
            case "bltz": Need(2); w.Add(E(Op.Blt, 0, Reg(a[0]), 0, BranchOff(a[1]))); return w;
            case "bgez": Need(2); w.Add(E(Op.Bge, 0, Reg(a[0]), 0, BranchOff(a[1]))); return w;
            case "blez": Need(2); w.Add(E(Op.Bge, 0, 0, Reg(a[0]), BranchOff(a[1]))); return w;
            case "bgtz": Need(2); w.Add(E(Op.Blt, 0, 0, Reg(a[0]), BranchOff(a[1]))); return w;
            case "bgt": Need(3); w.Add(E(Op.Blt, 0, Reg(a[1]), Reg(a[0]), BranchOff(a[2]))); return w;
            case "ble": Need(3); w.Add(E(Op.Bge, 0, Reg(a[1]), Reg(a[0]), BranchOff(a[2]))); return w;
            case "bgtu": Need(3); w.Add(E(Op.Bltu, 0, Reg(a[1]), Reg(a[0]), BranchOff(a[2]))); return w;
            case "bleu": Need(3); w.Add(E(Op.Bgeu, 0, Reg(a[1]), Reg(a[0]), BranchOff(a[2]))); return w;
        }

        if (!RealOps.TryGetValue(mn, out Op op)) throw new AsmError($"instrução desconhecida '{mn}'");
        Encoder.TryFormat(op, out Fmt fmt);
        switch (fmt)
        {
            case Fmt.R: Need(3); w.Add(E(op, Reg(a[0]), Reg(a[1]), Reg(a[2]))); break;
            case Fmt.I when op == Op.Jalr:
                if (a.Count == 1) w.Add(E(op, 1, Reg(a[0])));
                else if (a.Count == 2 && a[1].Contains('(')) { var (im, r) = ParseMem(a[1]); w.Add(E(op, Reg(a[0]), r, imm: Imm12(im))); }
                else { Need(3); w.Add(E(op, Reg(a[0]), Reg(a[1]), imm: Imm12(a[2]))); }
                break;
            case Fmt.I: Need(3); w.Add(E(op, Reg(a[0]), Reg(a[1]), imm: Imm12(a[2]))); break;
            case Fmt.Shift:
                {
                    Need(3); long sh = ev(a[2]);
                    if (sh < 0 || sh > 31) throw new AsmError("deslocamento deve estar entre 0 e 31");
                    w.Add(E(op, Reg(a[0]), Reg(a[1]), imm: (int)sh)); break;
                }
            case Fmt.Load: { Need(2); var (im, r) = ParseMem(a[1]); w.Add(E(op, Reg(a[0]), r, imm: Imm12(im))); break; }
            case Fmt.Store: { Need(2); var (im, r) = ParseMem(a[1]); w.Add(E(op, 0, r, Reg(a[0]), Imm12(im))); break; }
            case Fmt.B: Need(3); w.Add(E(op, 0, Reg(a[0]), Reg(a[1]), BranchOff(a[2]))); break;
            case Fmt.U:
                {
                    Need(2); long v = ev(a[1]);
                    if (v < 0 || v > 0xFFFFF) throw new AsmError("imediato de 20 bits fora da faixa");
                    w.Add(E(op, Reg(a[0]), imm: (int)((uint)v << 12))); break;
                }
            case Fmt.J:
                if (a.Count == 1) w.Add(E(op, 1, imm: JalOff(a[0])));
                else { Need(2); w.Add(E(op, Reg(a[0]), imm: JalOff(a[1]))); }
                break;
            case Fmt.Ldinc:
                {
                    Need(2);
                    int rs1;
                    if (a[1].Contains('(')) { var (im, r) = ParseMem(a[1]); if (ev(im) != 0) throw new AsmError("ldinc não aceita deslocamento (use ldinc rd, (rs1))"); rs1 = r; }
                    else rs1 = Reg(a[1]);
                    w.Add(E(op, Reg(a[0]), rs1)); break;
                }
            case Fmt.Sys: Need(0); w.Add(E(op)); break;
            default: throw new AsmError($"formato não tratado para '{mn}'");
        }
        return w;
    }
}
