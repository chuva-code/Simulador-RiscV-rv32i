namespace RiscVSim.Core;

/// <summary>
/// Controlador de memória (MMU): fica entre a CPU e o barramento, decide se o acesso passa pela cache,
/// gerencia o preenchimento por bloco e calcula a latência do acesso em picossegundos.
/// </summary>
public sealed class Mmu
{
    readonly Bus bus;
    public Cache? Cache { get; }
    public int RamAccessPs { get; }
    public int RamBurstPs { get; }

    /// <summary>Latência do último acesso em ps (0 = coube dentro do estágio, como um acerto de cache).</summary>
    public int LastLatencyPs { get; private set; }

    public Mmu(Bus bus, CacheConfig? cache, int ramAccessPs, int ramBurstPs)
    {
        this.bus = bus;
        Cache = cache is { Enabled: true } ? new Cache(cache) : null;
        RamAccessPs = ramAccessPs; RamBurstPs = ramBurstPs;
    }

    static bool Cacheable(uint addr) => addr < MemoryMap.MmioBase;

    public uint Read(uint addr, int size)
    {
        if (Cache != null && Cacheable(addr))
        {
            if (Cache.TryRead(addr, size, out uint v)) { LastLatencyPs = 0; return v; }
            uint r = Cache.Fill(addr, size, a => bus.Read(a, 4));
            LastLatencyPs = RamAccessPs + (Cache.WordsPerBlock - 1) * RamBurstPs;
            return r;
        }
        LastLatencyPs = RamAccessPs;
        return bus.Read(addr, size);
    }

    public void Write(uint addr, uint value, int size)
    {
        bus.Write(addr, value, size);          // write-through: a RAM sempre fica atualizada
        if (Cache != null && Cacheable(addr)) Cache.Write(addr, value, size);
        LastLatencyPs = RamAccessPs;
    }

    /// <summary>Quantos ciclos extras (além do 1 normal) esse acesso custa para um clock de periodPs.</summary>
    public int ExtraCycles(int periodPs) => LastLatencyPs <= 0 ? 0 : (LastLatencyPs + periodPs - 1) / periodPs - 1;
}
