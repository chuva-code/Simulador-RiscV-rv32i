using System.Text;

namespace RiscVSim.Core;

public enum BusControl { Idle, Read, Write }

public interface IDevice
{
    string Name { get; }
    uint Base { get; }
    uint Size { get; }
    uint Read(uint offset, int size);
    void Write(uint offset, uint value, int size);
}

/// <summary>
/// Barramento do sistema: dados de 32 bits, endereços de 32 bits e linhas de controle (leitura/escrita).
/// Também expõe a linha de interrupção vinda dos periféricos.
/// </summary>
public sealed class Bus
{
    readonly List<IDevice> devices = new();

    // Estado dos três barramentos (útil para a interface gráfica)
    public uint Address { get; private set; }
    public uint Data { get; private set; }
    public BusControl Control { get; private set; }
    public int AccessSize { get; private set; }
    public long ReadCount { get; private set; }
    public long WriteCount { get; private set; }

    public Peripherals? Peripherals { get; set; }

    public void Attach(IDevice d) => devices.Add(d);
    public IReadOnlyList<IDevice> Devices => devices;

    public bool IrqRequested => Peripherals?.IrqRequested ?? false;
    public void AckIrq() { if (Peripherals != null) Peripherals.IrqPending = false; }

    IDevice Find(uint addr, int size)
    {
        foreach (var d in devices)
            if (addr >= d.Base && addr - d.Base + (uint)size <= d.Size) return d;
        throw new BusFaultException($"Endereço 0x{addr:X8} não está mapeado");
    }

    static void CheckAlign(uint addr, int size)
    {
        if ((addr & (uint)(size - 1)) != 0)
            throw new MisalignedAccessException($"Acesso de {size} bytes desalinhado em 0x{addr:X8}");
    }

    public uint Read(uint addr, int size)
    {
        CheckAlign(addr, size);
        Address = addr; Control = BusControl.Read; AccessSize = size; ReadCount++;
        var d = Find(addr, size);
        Data = d.Read(addr - d.Base, size);
        return Data;
    }

    public void Write(uint addr, uint value, int size)
    {
        CheckAlign(addr, size);
        Address = addr; Control = BusControl.Write; AccessSize = size; WriteCount++;
        var d = Find(addr, size);
        Data = value;
        d.Write(addr - d.Base, value, size);
    }
}

/// <summary>Bloco de memória organizado como matriz de palavras de 32 bits (usado para RAM e VRAM).</summary>
public sealed class MemoryBlock : IDevice
{
    readonly uint[] words;
    public string Name { get; }
    public uint Base { get; }
    public uint Size { get; }

    public MemoryBlock(string name, uint @base, uint size)
    {
        Name = name; Base = @base; Size = size;
        words = new uint[size / 4];
    }

    public uint Read(uint offset, int size)
    {
        uint w = words[offset >> 2];
        int sh = (int)(offset & 3) * 8;
        return size switch { 4 => w, 2 => (w >> sh) & 0xFFFF, _ => (w >> sh) & 0xFF };
    }

    public void Write(uint offset, uint value, int size)
    {
        int i = (int)(offset >> 2);
        int sh = (int)(offset & 3) * 8;
        switch (size)
        {
            case 4: words[i] = value; break;
            case 2: words[i] = (words[i] & ~(0xFFFFu << sh)) | ((value & 0xFFFF) << sh); break;
            default: words[i] = (words[i] & ~(0xFFu << sh)) | ((value & 0xFF) << sh); break;
        }
    }

    public uint PeekWord(uint offset) => words[offset >> 2];
    public byte PeekByte(uint offset) => (byte)(words[offset >> 2] >> (int)((offset & 3) * 8));
    public void Clear() => Array.Clear(words);

    public void LoadBytes(byte[] image)
    {
        if (image.Length > Size) throw new BusFaultException("Programa maior que a memória");
        for (int i = 0; i < image.Length; i++) Write((uint)i, image[i], 1);
    }
}

/// <summary>Faixa reservada para expansão futura: qualquer acesso é uma falha de barramento.</summary>
public sealed class ReservedArea : IDevice
{
    public string Name => "Reservada";
    public uint Base => MemoryMap.ReservedBase;
    public uint Size => MemoryMap.ReservedSize;
    public uint Read(uint offset, int size) => throw new BusFaultException($"Leitura na área reservada 0x{Base + offset:X8}");
    public void Write(uint offset, uint value, int size) => throw new BusFaultException($"Escrita na área reservada 0x{Base + offset:X8}");
}

/// <summary>Periféricos mapeados em memória: UART (saída de texto), teclado e controle de interrupção.</summary>
public sealed class Peripherals : IDevice
{
    readonly Queue<byte> kbd = new();
    public string Name => "Periféricos (E/S mapeada)";
    public uint Base => MemoryMap.MmioBase;
    public uint Size => MemoryMap.MmioSize;

    public StringBuilder UartOutput { get; } = new();
    public event Action<char>? UartChar;

    public bool IrqEnabled { get; set; }
    public bool IrqPending { get; set; }
    /// <summary>Tecla específica que dispara a interrupção externa (sem diferenciar maiúsculas).</summary>
    public char TriggerKey { get; set; } = 'I';
    public bool IrqRequested => IrqEnabled && IrqPending;

    public void KeyPressed(char c)
    {
        if (kbd.Count < 256) kbd.Enqueue((byte)c);
        if (char.ToUpperInvariant(c) == char.ToUpperInvariant(TriggerKey)) IrqPending = true;
    }

    public void Reset()
    {
        kbd.Clear(); UartOutput.Clear(); IrqEnabled = false; IrqPending = false;
    }

    public uint Read(uint offset, int size) => offset switch
    {
        MemoryMap.KbdStatus => kbd.Count > 0 ? 1u : 0u,
        MemoryMap.KbdData => kbd.Count > 0 ? kbd.Dequeue() : 0u,
        MemoryMap.IrqCtrl => (IrqEnabled ? 1u : 0u) | (IrqPending ? 2u : 0u),
        _ => 0u
    };

    public void Write(uint offset, uint value, int size)
    {
        switch (offset)
        {
            case MemoryMap.UartTx:
                char ch = (char)(value & 0xFF);
                UartOutput.Append(ch);
                UartChar?.Invoke(ch);
                break;
            case MemoryMap.IrqCtrl:
                IrqEnabled = (value & 1) != 0;
                if ((value & 2) != 0) IrqPending = false;
                break;
        }
    }
}
