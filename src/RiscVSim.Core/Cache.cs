namespace RiscVSim.Core;

public enum ReplacementPolicy { Lru, Fifo }

public sealed class CacheConfig
{
    public bool Enabled { get; set; } = true;
    /// <summary>Total de linhas (o enunciado pede 256).</summary>
    public int Lines { get; set; } = 256;
    /// <summary>Vias por conjunto: 1 = mapeamento direto, Lines = totalmente associativa.</summary>
    public int Ways { get; set; } = 4;
    public int BlockBytes { get; set; } = 16;
    public ReplacementPolicy Policy { get; set; } = ReplacementPolicy.Lru;
}

public readonly record struct CacheLineInfo(int Set, int Way, bool Valid, uint Tag, uint BlockAddress);

/// <summary>
/// Cache associativa por conjuntos (direta quando Ways = 1), política write-through com no-write-allocate.
/// </summary>
public sealed class Cache
{
    sealed class Line
    {
        public bool Valid; public uint Tag; public uint[] Data = Array.Empty<uint>();
        public long LastUse; public long Loaded;
    }

    readonly Line[] lines;
    long tick;
    public CacheConfig Config { get; }
    public int Sets { get; }
    public int WordsPerBlock { get; }

    public long ReadHits, ReadMisses, WriteHits, WriteMisses, Evictions;
    public long Hits => ReadHits + WriteHits;
    public long Misses => ReadMisses + WriteMisses;
    public double HitRate => Hits + Misses == 0 ? 0 : (double)Hits / (Hits + Misses);

    public Cache(CacheConfig cfg)
    {
        if (cfg.Lines % cfg.Ways != 0) throw new ArgumentException("Lines deve ser múltiplo de Ways");
        if (cfg.BlockBytes < 4 || (cfg.BlockBytes & (cfg.BlockBytes - 1)) != 0) throw new ArgumentException("BlockBytes deve ser potência de 2 (>= 4)");
        Config = cfg;
        Sets = cfg.Lines / cfg.Ways;
        WordsPerBlock = cfg.BlockBytes / 4;
        lines = new Line[cfg.Lines];
        for (int i = 0; i < lines.Length; i++) lines[i] = new Line { Data = new uint[WordsPerBlock] };
    }

    void Decompose(uint addr, out int set, out uint tag, out int word)
    {
        uint block = addr / (uint)Config.BlockBytes;
        set = (int)(block % (uint)Sets);
        tag = block / (uint)Sets;
        word = (int)((addr % (uint)Config.BlockBytes) / 4);
    }

    Line? Lookup(int set, uint tag)
    {
        for (int w = 0; w < Config.Ways; w++)
        {
            var l = lines[set * Config.Ways + w];
            if (l.Valid && l.Tag == tag) return l;
        }
        return null;
    }

    static uint Extract(uint word, uint addr, int size)
    {
        int sh = (int)(addr & 3) * 8;
        return size switch { 4 => word, 2 => (word >> sh) & 0xFFFF, _ => (word >> sh) & 0xFF };
    }

    public bool TryRead(uint addr, int size, out uint value)
    {
        Decompose(addr, out int set, out uint tag, out int word);
        var l = Lookup(set, tag);
        if (l == null) { ReadMisses++; value = 0; return false; }
        ReadHits++;
        l.LastUse = ++tick;
        value = Extract(l.Data[word], addr, size);
        return true;
    }

    /// <summary>Traz o bloco de addr para a cache (escolhendo vítima pela política) e devolve o valor pedido.</summary>
    public uint Fill(uint addr, int size, Func<uint, uint> readWord)
    {
        Decompose(addr, out int set, out uint tag, out int word);
        int victim = -1;
        for (int w = 0; w < Config.Ways; w++)
            if (!lines[set * Config.Ways + w].Valid) { victim = w; break; }
        if (victim < 0)
        {
            Evictions++;
            long best = long.MaxValue;
            for (int w = 0; w < Config.Ways; w++)
            {
                var l = lines[set * Config.Ways + w];
                long key = Config.Policy == ReplacementPolicy.Lru ? l.LastUse : l.Loaded;
                if (key < best) { best = key; victim = w; }
            }
        }
        var line = lines[set * Config.Ways + victim];
        uint blockBase = addr & ~(uint)(Config.BlockBytes - 1);
        for (int i = 0; i < WordsPerBlock; i++) line.Data[i] = readWord(blockBase + (uint)(i * 4));
        line.Valid = true; line.Tag = tag; line.Loaded = ++tick; line.LastUse = tick;
        return Extract(line.Data[word], addr, size);
    }

    /// <summary>Escrita: atualiza a linha se estiver presente (write-through; em miss não aloca).</summary>
    public void Write(uint addr, uint value, int size)
    {
        Decompose(addr, out int set, out uint tag, out int word);
        var l = Lookup(set, tag);
        if (l == null) { WriteMisses++; return; }
        WriteHits++;
        l.LastUse = ++tick;
        int sh = (int)(addr & 3) * 8;
        switch (size)
        {
            case 4: l.Data[word] = value; break;
            case 2: l.Data[word] = (l.Data[word] & ~(0xFFFFu << sh)) | ((value & 0xFFFF) << sh); break;
            default: l.Data[word] = (l.Data[word] & ~(0xFFu << sh)) | ((value & 0xFF) << sh); break;
        }
    }

    public void Invalidate()
    {
        foreach (var l in lines) l.Valid = false;
        ReadHits = ReadMisses = WriteHits = WriteMisses = Evictions = 0; tick = 0;
    }

    public IEnumerable<CacheLineInfo> Dump()
    {
        for (int s = 0; s < Sets; s++)
            for (int w = 0; w < Config.Ways; w++)
            {
                var l = lines[s * Config.Ways + w];
                uint blockAddr = (l.Tag * (uint)Sets + (uint)s) * (uint)Config.BlockBytes;
                yield return new CacheLineInfo(s, w, l.Valid, l.Tag, blockAddr);
            }
    }
}
