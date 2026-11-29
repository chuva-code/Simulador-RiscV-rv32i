using System.Text;

namespace RiscVSim.Core;

/// <summary>Converte o conteúdo da VRAM em texto ASCII (80x25; bytes não imprimíveis viram espaço).</summary>
public static class VramDisplay
{
    public static string Render(MemoryBlock vram, bool frame = true)
    {
        var sb = new StringBuilder();
        string bar = new string('-', MemoryMap.VramCols);
        if (frame) sb.Append('+').Append(bar).Append("+\n");
        for (int r = 0; r < MemoryMap.VramRows; r++)
        {
            if (frame) sb.Append('|');
            for (int c = 0; c < MemoryMap.VramCols; c++)
            {
                byte b = vram.PeekByte((uint)(r * MemoryMap.VramCols + c));
                sb.Append(b >= 32 && b < 127 ? (char)b : ' ');
            }
            if (frame) sb.Append('|');
            sb.Append('\n');
        }
        if (frame) sb.Append('+').Append(bar).Append("+\n");
        return sb.ToString();
    }
}
