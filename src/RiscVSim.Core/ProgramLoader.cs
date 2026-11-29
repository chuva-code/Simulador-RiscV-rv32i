using System.Globalization;

namespace RiscVSim.Core;

/// <summary>Carrega programas de .asm/.s (montados), .hex (uma palavra de 32 bits em hexadecimal por token) ou .bin (bytes crus).</summary>
public static class ProgramLoader
{
    public static AssemblyResult Load(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        var res = new AssemblyResult();
        switch (ext)
        {
            case ".bin":
                res.Image = File.ReadAllBytes(path);
                break;
            case ".hex":
                {
                    var bytes = new List<byte>();
                    foreach (var line in File.ReadAllLines(path))
                    {
                        string t = line.Split('#', ';')[0];
                        foreach (var tok in t.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string h = tok.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? tok[2..] : tok;
                            if (!uint.TryParse(h, NumberStyles.HexNumber, null, out uint w)) { res.Errors.Add($"palavra hex inválida '{tok}'"); continue; }
                            for (int k = 0; k < 4; k++) bytes.Add((byte)(w >> (8 * k)));
                        }
                    }
                    res.Image = bytes.ToArray();
                    break;
                }
            default:
                return Assembler.Assemble(File.ReadAllText(path));
        }
        return res;
    }
}
