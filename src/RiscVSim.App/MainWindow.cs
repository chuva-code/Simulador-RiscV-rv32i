using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RiscVSim.Core;
using Control = Avalonia.Controls.Control;

namespace RiscVSim.App;

/// <summary>
/// Janela principal, montada em código (sem XAML) para manter tudo num lugar só.
/// Painéis: editor de assembly, registradores editáveis, e abas com VRAM, terminal, memória editável,
/// código desmontado, cache, pipeline e barramento.
/// </summary>
public sealed class MainWindow : Window
{
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, monospace");

    // --- estado da simulação ---
    Machine machine = null!;
    AssemblyResult? assembly;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    uint[] prevRegs = new uint[32];
    bool initialized;
    int stepsPerTick = 100;
    string terminalText = "(o terminal só é atualizado a cada N instruções)";

    // --- controles ---
    readonly TextBox editor = new() { AcceptsReturn = true, AcceptsTab = true, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.NoWrap };
    readonly TextBlock log = new() { FontFamily = Mono, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock pcText = new() { FontFamily = Mono, FontWeight = FontWeight.Bold, Margin = new Thickness(4) };
    readonly TextBox[] regBoxes = new TextBox[32];
    readonly TextBlock vramLive = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock terminal = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock uartText = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock keyLog = new() { FontFamily = Mono, FontSize = 11 };
    readonly TextBlock memDump = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock codeView = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock cacheView = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock pipeView = new() { FontFamily = Mono, FontSize = 13 };
    readonly TextBlock busView = new() { FontFamily = Mono, FontSize = 12 };
    readonly TextBlock status = new() { FontFamily = Mono, FontSize = 12, Margin = new Thickness(6, 3) };
    readonly TextBox memAddr = new() { Text = "00000", Width = 90, FontFamily = Mono };
    readonly TextBox memWriteAddr = new() { Watermark = "endereço", Width = 90, FontFamily = Mono };
    readonly TextBox memWriteVal = new() { Watermark = "valor hex", Width = 100, FontFamily = Mono };
    readonly Button runBtn = new() { Content = "Executar", Margin = new Thickness(2) };
    readonly ComboBox cpuCombo = new() { ItemsSource = new[] { "Ciclo único", "Pipeline 5 estágios" }, SelectedIndex = 0 };
    readonly CheckBox cacheCheck = new() { Content = "Cache (256 linhas)", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox waysCombo = new() { ItemsSource = new[] { "1 via (direto)", "2 vias", "4 vias", "8 vias" }, SelectedIndex = 2 };
    readonly ComboBox policyCombo = new() { ItemsSource = new[] { "LRU", "FIFO" }, SelectedIndex = 0 };
    readonly ComboBox speedCombo = new() { ItemsSource = new[] { "1 passo/quadro", "10", "100", "1.000", "10.000", "100.000" }, SelectedIndex = 2 };
    readonly TextBox vramInterval = new() { Text = "1000", Width = 70, FontFamily = Mono };
    readonly ComboBox examples = new() { MinWidth = 190 };
    readonly TabControl tabs = new();

    public MainWindow()
    {
        Title = "Simulador RISC-V RV32I - Grupo 5 (LDINC)";
        Width = 1500; Height = 900;
        Content = BuildLayout();
        LoadExamples();
        timer.Tick += (_, _) => OnTick();
        initialized = true;
        LoadProgram();
    }

    // =====================================================================  layout
    Control BuildLayout()
    {
        var root = new DockPanel();

        // barra superior
        var top = new WrapPanel { Margin = new Thickness(4) };
        Button B(string text, Action act)
        {
            var b = new Button { Content = text, Margin = new Thickness(2) };
            b.Click += (_, _) => Safe(act);
            return b;
        }
        Control Lbl(string t) => new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0) };

        top.Children.Add(B("Abrir .asm", () => _ = OpenFileAsync()));
        top.Children.Add(Lbl("Exemplos:")); top.Children.Add(examples);
        top.Children.Add(B("Montar e carregar", LoadProgram));
        top.Children.Add(B("Passo", StepOnce));
        runBtn.Click += (_, _) => Safe(ToggleRun);
        top.Children.Add(runBtn);
        top.Children.Add(B("Reiniciar", ResetMachine));
        top.Children.Add(Lbl("Velocidade:")); top.Children.Add(speedCombo);
        top.Children.Add(Lbl("CPU:")); top.Children.Add(cpuCombo);
        top.Children.Add(cacheCheck); top.Children.Add(waysCombo); top.Children.Add(policyCombo);
        top.Children.Add(Lbl("VRAM → terminal a cada N instr.:")); top.Children.Add(vramInterval);
        top.Children.Add(B("Pressionar tecla I", () => PressKey('I')));
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

        DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);

        // mudanças de configuração recarregam o programa
        cpuCombo.SelectionChanged += (_, _) => { if (initialized) Safe(LoadProgram); };
        waysCombo.SelectionChanged += (_, _) => { if (initialized) Safe(LoadProgram); };
        policyCombo.SelectionChanged += (_, _) => { if (initialized) Safe(LoadProgram); };
        cacheCheck.IsCheckedChanged += (_, _) => { if (initialized) Safe(LoadProgram); };
        vramInterval.LostFocus += (_, _) => { if (initialized) Safe(LoadProgram); };
        speedCombo.SelectionChanged += (_, _) => stepsPerTick = new[] { 1, 10, 100, 1000, 10000, 100000 }[Math.Max(0, speedCombo.SelectedIndex)];
        examples.SelectionChanged += (_, _) => { if (initialized) Safe(LoadSelectedExample); };

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("380,330,*") };

        // coluna 1: editor + log
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetRow(editor, 0); left.Children.Add(editor);
        var logScroll = new ScrollViewer { Content = log, MaxHeight = 140 };
        Grid.SetRow(logScroll, 1); left.Children.Add(logScroll);
        Grid.SetColumn(left, 0); main.Children.Add(left);

        // coluna 2: registradores
        var regPanel = new DockPanel();
        DockPanel.SetDock(pcText, Dock.Top); regPanel.Children.Add(pcText);
        var hint = new TextBlock { Text = "Edite um valor em hex e tecle Enter para alterar o registrador.", FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 4) };
        DockPanel.SetDock(hint, Dock.Top); regPanel.Children.Add(hint);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        for (int r = 0; r < 16; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < 32; i++)
        {
            int idx = i;
            var tb = new TextBox { FontFamily = Mono, FontSize = 12, MinWidth = 90, Padding = new Thickness(4, 1), Margin = new Thickness(1) };
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) Safe(() => ApplyRegister(idx, tb.Text)); };
            regBoxes[i] = tb;
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 1) };
            cell.Children.Add(new TextBlock { Text = $"x{i,-2} {RegisterFile.AbiNames[i],-4}", FontFamily = Mono, FontSize = 12, Width = 78, VerticalAlignment = VerticalAlignment.Center });
            cell.Children.Add(tb);
            Grid.SetRow(cell, i % 16); Grid.SetColumn(cell, i / 16);
            grid.Children.Add(cell);
        }
        regPanel.Children.Add(new ScrollViewer { Content = grid });
        Grid.SetColumn(regPanel, 1); main.Children.Add(regPanel);

        // coluna 3: abas
        tabs.Items.Add(new TabItem { Header = "VRAM ao vivo", Content = new ScrollViewer { Content = vramLive } });
        tabs.Items.Add(new TabItem { Header = "Terminal (E/S programada)", Content = BuildTerminalTab() });
        tabs.Items.Add(new TabItem { Header = "Memória", Content = BuildMemoryTab() });
        tabs.Items.Add(new TabItem { Header = "Código", Content = new ScrollViewer { Content = codeView } });
        tabs.Items.Add(new TabItem { Header = "Cache", Content = new ScrollViewer { Content = cacheView } });
        tabs.Items.Add(new TabItem { Header = "Pipeline", Content = new ScrollViewer { Content = pipeView, Margin = new Thickness(8) } });
        tabs.Items.Add(new TabItem { Header = "Barramento", Content = new ScrollViewer { Content = busView, Margin = new Thickness(8) } });
        tabs.Items.Add(new TabItem { Header = "Teclado/UART", Content = BuildKeyboardTab() });
        Grid.SetColumn(tabs, 2); main.Children.Add(tabs);

        root.Children.Add(main);
        return root;
    }

    Control BuildTerminalTab()
    {
        var p = new DockPanel();
        var note = new TextBlock { Text = "Mostra o conteúdo da VRAM como ASCII, enviado ao terminal a cada N instruções executadas (campo na barra superior).", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
        DockPanel.SetDock(note, Dock.Top); p.Children.Add(note);
        p.Children.Add(new ScrollViewer { Content = terminal });
        return p;
    }

    Control BuildMemoryTab()
    {
        var p = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(4) };
        bar.Children.Add(new TextBlock { Text = "Ir para (hex):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        bar.Children.Add(memAddr);
        var goBtn = new Button { Content = "Ver", Margin = new Thickness(4, 0) };
        goBtn.Click += (_, _) => RefreshMemory();
        bar.Children.Add(goBtn);
        bar.Children.Add(new TextBlock { Text = "   Escrever palavra:", VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(memWriteAddr); bar.Children.Add(memWriteVal);
        var wr = new Button { Content = "Escrever", Margin = new Thickness(4, 0) };
        wr.Click += (_, _) => Safe(WriteMemory);
        bar.Children.Add(wr);
        DockPanel.SetDock(bar, Dock.Top); p.Children.Add(bar);
        var hint = new TextBlock { Text = "Escrever em endereços de instruções altera o programa em execução (passa pela MMU/cache, então a cache continua coerente).", FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0) };
        DockPanel.SetDock(hint, Dock.Top); p.Children.Add(hint);
        p.Children.Add(new ScrollViewer { Content = memDump });
        return p;
    }

    Control BuildKeyboardTab()
    {
        var p = new StackPanel { Margin = new Thickness(8), Spacing = 6 };
        var capture = new Border
        {
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(2), Padding = new Thickness(12), Focusable = true,
            Child = new TextBlock { Text = "Clique aqui e digite para enviar teclas ao teclado simulado.\nA tecla I dispara a interrupção externa.", TextWrapping = TextWrapping.Wrap }
        };
        capture.PointerPressed += (_, _) => capture.Focus();
        capture.KeyDown += (_, e) =>
        {
            char? ch = KeyToChar(e.Key);
            if (ch.HasValue) { Safe(() => PressKey(ch.Value)); e.Handled = true; }
        };
        capture.GotFocus += (_, _) => capture.BorderBrush = Brushes.LimeGreen;
        capture.LostFocus += (_, _) => capture.BorderBrush = Brushes.Gray;
        p.Children.Add(capture);
        p.Children.Add(new TextBlock { Text = "Teclas enviadas:", FontWeight = FontWeight.Bold });
        p.Children.Add(keyLog);
        p.Children.Add(new TextBlock { Text = "Saída da UART (0x9FC00):", FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 0) });
        p.Children.Add(uartText);
        return p;
    }

    static char? KeyToChar(Key k)
    {
        string n = k.ToString();
        if (n.Length == 1 && char.IsLetter(n[0])) return n[0];
        if (n.Length == 2 && n[0] == 'D' && char.IsDigit(n[1])) return n[1];
        return k == Key.Space ? ' ' : null;
    }

    // =====================================================================  ações
    void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { log.Text = "Erro: " + e.Message; }
    }

    MachineConfig BuildConfig()
    {
        int ways = new[] { 1, 2, 4, 8 }[Math.Max(0, waysCombo.SelectedIndex)];
        _ = int.TryParse(vramInterval.Text, out int interval);
        return new MachineConfig
        {
            Pipeline = cpuCombo.SelectedIndex == 1,
            Cache = new CacheConfig
            {
                Enabled = cacheCheck.IsChecked == true,
                Ways = ways,
                Policy = policyCombo.SelectedIndex == 1 ? ReplacementPolicy.Fifo : ReplacementPolicy.Lru
            },
            VramRefreshInterval = interval > 0 ? interval : 1000,
            KeyboardTrigger = 'I'
        };
    }

    void LoadProgram()
    {
        timer.Stop(); runBtn.Content = "Executar";
        var res = Assembler.Assemble(editor.Text ?? "");
        if (!res.Ok) { log.Text = string.Join("\n", res.Errors); return; }
        assembly = res;
        machine = new Machine(BuildConfig());
        machine.VramRefreshed += frame =>
            terminalText = $"[VRAM após {machine.Cpu.Metrics.Instructions} instruções]\n{frame}";
        machine.Load(res.Image);
        terminalText = "(aguardando a primeira atualização)";
        keyLog.Text = "";
        prevRegs = machine.Cpu.Regs.Snapshot();
        log.Text = $"Montado: {res.Image.Length} bytes, {res.Labels.Count} labels. Config: {machine.Cpu.Name}, " +
                   (machine.Mmu.Cache != null ? $"cache {machine.Config.Cache.Ways} vias {machine.Config.Cache.Policy}" : "sem cache");
        Refresh();
    }

    void ResetMachine()
    {
        timer.Stop(); runBtn.Content = "Executar";
        machine.Reset();
        terminalText = "(aguardando a primeira atualização)";
        keyLog.Text = "";
        prevRegs = machine.Cpu.Regs.Snapshot();
        Refresh();
    }

    void StepOnce()
    {
        timer.Stop(); runBtn.Content = "Executar";
        machine.Step();
        Refresh();
    }

    void ToggleRun()
    {
        if (timer.IsEnabled) { timer.Stop(); runBtn.Content = "Executar"; }
        else if (!machine.Halted) { timer.Start(); runBtn.Content = "Pausar"; }
    }

    void OnTick()
    {
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < stepsPerTick && sw.ElapsedMilliseconds < 12; i++)
            if (!machine.Step()) break;
        if (machine.Halted) { timer.Stop(); runBtn.Content = "Executar"; }
        Refresh();
    }

    void PressKey(char c)
    {
        machine.Peripherals.KeyPressed(c);
        keyLog.Text += (keyLog.Text?.Length ?? 0) > 200 ? "" : $"{c} ";
        bool trig = char.ToUpperInvariant(c) == char.ToUpperInvariant(machine.Peripherals.TriggerKey);
        log.Text = trig ? $"Tecla '{c}' pressionada: interrupção solicitada" +
                          (machine.Peripherals.IrqEnabled ? "." : " (mas o programa ainda não habilitou interrupções).")
                        : $"Tecla '{c}' pressionada (não é a tecla de interrupção).";
    }

    void ApplyRegister(int idx, string? text)
    {
        if (!uint.TryParse((text ?? "").Replace("0x", ""), System.Globalization.NumberStyles.HexNumber, null, out uint v))
        { log.Text = "Valor hexadecimal inválido"; return; }
        machine.Cpu.Regs.Write(idx, v);
        prevRegs = machine.Cpu.Regs.Snapshot();
        Refresh();
    }

    void WriteMemory()
    {
        if (!uint.TryParse(memWriteAddr.Text, System.Globalization.NumberStyles.HexNumber, null, out uint a) ||
            !uint.TryParse(memWriteVal.Text, System.Globalization.NumberStyles.HexNumber, null, out uint v))
        { log.Text = "Endereço/valor hexadecimal inválido"; return; }
        machine.Mmu.Write(a, v, 4);
        log.Text = $"Escrito 0x{v:X8} em 0x{a:X8}";
        Refresh();
    }

    void LoadExamples()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "programs");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.asm").OrderBy(f => f).ToArray() : Array.Empty<string>();
        examples.ItemsSource = files.Select(Path.GetFileName).ToArray();
        string first = files.FirstOrDefault(f => f.EndsWith("teste_completo.asm")) ?? files.FirstOrDefault() ?? "";
        editor.Text = first != "" ? File.ReadAllText(first) : "li a0, 42\necall\n";
        if (first != "") examples.SelectedItem = Path.GetFileName(first);
    }

    void LoadSelectedExample()
    {
        if (examples.SelectedItem is not string name) return;
        string path = Path.Combine(AppContext.BaseDirectory, "programs", name);
        if (File.Exists(path)) { editor.Text = File.ReadAllText(path); LoadProgram(); }
    }

    async Task OpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Abrir programa RISC-V",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Assembly RISC-V") { Patterns = new[] { "*.asm", "*.s" } }, FilePickerFileTypes.All }
        });
        if (files.Count == 0) return;
        await using var s = await files[0].OpenReadAsync();
        using var r = new StreamReader(s);
        editor.Text = await r.ReadToEndAsync();
        LoadProgram();
    }

    // =====================================================================  atualização da tela
    void Refresh()
    {
        var cpu = machine.Cpu;
        pcText.Text = $"PC = 0x{cpu.Pc:X8}   [{cpu.Name}]" + (cpu.Halted ? (cpu.Fault != null ? "   FALHA" : "   PARADO (ecall)") : "");
        var snap = cpu.Regs.Snapshot();
        for (int i = 0; i < 32; i++)
        {
            if (!regBoxes[i].IsFocused) regBoxes[i].Text = snap[i].ToString("X8");
            regBoxes[i].Foreground = snap[i] != prevRegs[i] ? Brushes.Orange : Brushes.WhiteSmoke;
        }
        prevRegs = snap;

        var m = cpu.Metrics;
        string cacheInfo = machine.Mmu.Cache is { } c
            ? $"cache: {c.Hits} acertos / {c.Misses} faltas ({c.HitRate:P1})" : "cache: desligada";
        status.Text = $"instr: {m.Instructions}   ciclos: {m.Cycles}   CPI: {m.Cpi:F2}   tempo modelado: {m.TimePs / 1000.0:F1} ns   " +
                      $"stalls: {m.DataStalls}   flushes: {m.ControlFlushes}   interrupções: {m.Interrupts}   {cacheInfo}" +
                      (cpu.Fault != null ? $"   FALHA: {cpu.Fault}" : "");

        terminal.Text = terminalText;
        uartText.Text = machine.Peripherals.UartOutput.ToString();

        switch (tabs.SelectedIndex)
        {
            case 0: vramLive.Text = VramDisplay.Render(machine.Vram); break;
            case 2: RefreshMemory(); break;
            case 3: RefreshCode(); break;
            case 4: RefreshCache(); break;
            case 5: RefreshPipeline(); break;
            case 6: RefreshBus(); break;
        }
    }

    void RefreshMemory()
    {
        if (!uint.TryParse(memAddr.Text, System.Globalization.NumberStyles.HexNumber, null, out uint start)) start = 0;
        start &= ~0xFu;
        var sb = new StringBuilder();
        sb.AppendLine("endereço   +0 +1 +2 +3 +4 +5 +6 +7 +8 +9 +A +B +C +D +E +F  ASCII");
        for (int row = 0; row < 24; row++)
        {
            uint a = start + (uint)(row * 16);
            sb.Append($"{a:X8}  ");
            var ascii = new StringBuilder();
            for (uint k = 0; k < 16; k++)
            {
                int? b = PeekByte(a + k);
                sb.Append(b.HasValue ? $" {b.Value:X2}" : " --");
                ascii.Append(b is >= 32 and < 127 ? (char)b.Value : '.');
            }
            sb.Append("  ").AppendLine(ascii.ToString());
        }
        sb.AppendLine("\n0x00000-0x7FFFF RAM | 0x80000-0x8FFFF VRAM | 0x90000-0x9FBFF reservada | 0x9FC00-0x9FFFF periféricos");
        memDump.Text = sb.ToString();
    }

    int? PeekByte(uint a)
    {
        if (a < MemoryMap.RamSize) return machine.Ram.PeekByte(a);
        if (a >= MemoryMap.VramBase && a < MemoryMap.VramBase + MemoryMap.VramSize) return machine.Vram.PeekByte(a - MemoryMap.VramBase);
        return null;
    }

    void RefreshCode()
    {
        uint pc = machine.Cpu.Pc;
        uint start = pc >= 16 ? pc - 16 : 0;
        start &= ~3u;
        var sb = new StringBuilder();
        for (int i = 0; i < 32 && start + (uint)(i * 4) < MemoryMap.RamSize; i++)
        {
            uint a = start + (uint)(i * 4);
            uint w = machine.Ram.PeekWord(a);
            string label = assembly != null ? assembly.Labels.FirstOrDefault(kv => kv.Value == a).Key ?? "" : "";
            int line = assembly != null && assembly.AddressToLine.TryGetValue(a, out int l) ? l : 0;
            sb.AppendLine($"{(a == pc ? "►" : " ")} {a:X5}  {w:X8}  {Disassembler.Disassemble(w, a),-28} {(label != "" ? label + ":" : ""),-12} {(line > 0 ? "linha " + line : "")}");
        }
        codeView.Text = sb.ToString();
    }

    void RefreshCache()
    {
        var c = machine.Mmu.Cache;
        if (c == null) { cacheView.Text = "Cache desligada."; return; }
        var sb = new StringBuilder();
        sb.AppendLine($"Linhas: {c.Config.Lines}   vias: {c.Config.Ways}   conjuntos: {c.Sets}   bloco: {c.Config.BlockBytes} B   política: {c.Config.Policy}   escrita: write-through, sem alocação em falta de escrita");
        sb.AppendLine($"Leitura  : {c.ReadHits} acertos, {c.ReadMisses} faltas");
        sb.AppendLine($"Escrita  : {c.WriteHits} acertos, {c.WriteMisses} faltas");
        sb.AppendLine($"Taxa de acerto: {c.HitRate:P2}   evicções: {c.Evictions}");
        sb.AppendLine("\nLinhas válidas (conjunto/via: bloco de memória que ela guarda):");
        int shown = 0;
        foreach (var l in c.Dump().Where(x => x.Valid))
        {
            sb.AppendLine($"  conj {l.Set,3} via {l.Way}: bloco 0x{l.BlockAddress:X6}  (tag 0x{l.Tag:X})");
            if (++shown >= 120) { sb.AppendLine("  ..."); break; }
        }
        cacheView.Text = sb.ToString();
    }

    void RefreshPipeline()
    {
        var stages = machine.Cpu.StageView();
        if (stages == null) { pipeView.Text = "Processador de ciclo único: cada instrução passa por todas as etapas no mesmo ciclo.\nTroque a CPU para 'Pipeline 5 estágios' para ver os estágios."; return; }
        var m = machine.Cpu.Metrics;
        var names = new[] { "IF  (busca)    ", "ID  (decodifica)", "EX  (ULA)      ", "MEM (memória)   ", "WB  (escrita)   " };
        var sb = new StringBuilder();
        for (int i = 0; i < 5; i++) sb.AppendLine($"{names[i]} │ {stages[i]}");
        sb.AppendLine($"\nciclos: {m.Cycles}   instruções concluídas: {m.Instructions}   CPI: {m.Cpi:F2}");
        sb.AppendLine($"stalls load-use: {m.DataStalls}   flushes de desvio: {m.ControlFlushes}   ciclos esperando memória: {m.MemStallCycles}");
        sb.AppendLine("\nForwarding: EX/MEM → EX e MEM/WB → EX. Desvio resolvido em EX (predição 'não tomado', 2 bolhas se tomado).");
        sb.AppendLine("LDINC escreve 2 registradores no WB: rd = dado lido, rs1 = rs1 + 4.");
        pipeView.Text = sb.ToString();
    }

    void RefreshBus()
    {
        var b = machine.Bus;
        var sb = new StringBuilder();
        sb.AppendLine("Barramento de endereços (32 bits): " + $"0x{b.Address:X8}");
        sb.AppendLine("Barramento de dados     (32 bits): " + $"0x{b.Data:X8}");
        sb.AppendLine($"Barramento de controle: {b.Control}   tamanho do acesso: {b.AccessSize} byte(s)");
        sb.AppendLine($"Leituras: {b.ReadCount}   escritas: {b.WriteCount}   linha de interrupção: {(b.IrqRequested ? "ATIVA" : "inativa")}");
        sb.AppendLine("\nDispositivos no barramento:");
        foreach (var d in b.Devices) sb.AppendLine($"  0x{d.Base:X5} - 0x{d.Base + d.Size - 1:X5}  {d.Name}");
        sb.AppendLine("\nRegistradores dos periféricos (base 0x9FC00):");
        sb.AppendLine("  +0x00 UART_TX (escrita)   +0x10 KBD_STATUS   +0x14 KBD_DATA   +0x20 IRQ_CTRL (bit0 = habilita)");
        busView.Text = sb.ToString();
    }
}
