# Simulador de Computador RISC-V (RV32I) em C#

Projeto final de Organização de Computadores (Unisantos). **Grupo 5**, instrução especial **LDINC**.

O simulador tem CPU RV32I, barramento, RAM/VRAM, periféricos mapeados em memória, cache, interrupção por teclado,
pipeline de 5 estágios e uma interface gráfica em Avalonia.

## Como compilar e rodar

Requisitos: **.NET 8 SDK** (https://dotnet.microsoft.com/download) e acesso ao NuGet na primeira compilação (o Avalonia é baixado).

```bash
dotnet build RiscVSim.sln

# interface gráfica (Avalonia)
dotnet run --project src/RiscVSim.App

# linha de comando
dotnet run --project src/RiscVSim.Cli -- run programs/teste_completo.asm
dotnet run --project src/RiscVSim.Cli -- run programs/teste_completo.asm --pipeline --regs
dotnet run --project src/RiscVSim.Cli -- bench programs/teste_cache.asm
dotnet run --project src/RiscVSim.Cli -- dis programs/teste_completo.asm

# testes automatizados
dotnet run --project tests/RiscVSim.Tests
```

Opções do CLI: `--pipeline`, `--no-cache`, `--ways N`, `--policy lru|fifo`, `--vram-interval N`, `--max-steps N`,
`--trace`, `--regs`, `--live`, `--quiet`, `--keys`, `--key-at N:C`, `--trigger C`.

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/RiscVSim.Core` | O simulador: ISA, decoder, ULA, CPUs, barramento, memória, cache/MMU, periféricos, montador |
| `src/RiscVSim.Cli` | Executável de linha de comando (run, bench, dis) |
| `src/RiscVSim.App` | Interface gráfica Avalonia |
| `tests/RiscVSim.Tests` | 40 testes (sem dependência externa de framework) |
| `programs/` | `teste_completo.asm`, `demo_interrupcao.asm`, `teste_cache.asm` |

## Arquitetura

```
 CPU (ciclo único ou pipeline) ──> MMU ──> Cache (opcional) ──> Barramento (dados 32b, endereços 32b, controle)
                                                                   ├─ RAM        0x00000 - 0x7FFFF
                                                                   ├─ VRAM       0x80000 - 0x8FFFF
                                                                   ├─ Reservada  0x90000 - 0x9FBFF  (acesso = falha de barramento)
                                                                   └─ Periféricos 0x9FC00 - 0x9FFFF (UART, teclado, controle de interrupção)
```

### Periféricos (offsets a partir de 0x9FC00)

| Offset | Registrador | Uso |
|---|---|---|
| 0x00 | UART_TX | escrever um byte envia o caractere ao terminal |
| 0x10 | KBD_STATUS | bit 0 = há tecla na fila |
| 0x14 | KBD_DATA | ler retira a tecla da fila |
| 0x20 | IRQ_CTRL | bit 0 = habilita interrupção externa (leitura: bit 1 = pendente) |

### VRAM

Tela de texto 80x25 a partir de `0x80000` (1 byte por caractere ASCII). A cada N instruções (configurável) a VRAM é
enviada ao terminal.

### Interrupção externa (teclado)

A tecla **I** (configurável) solicita interrupção. Se o programa habilitou (`sw 1, IRQ_CTRL`), a CPU guarda o PC,
desvia para o vetor fixo **0x100** na RAM e a rotina termina com **MRET**, que devolve o fluxo ao programa. Não há salvamento
automático de registradores: a rotina de exemplo usa só `t5`/`t6` (x30/x31), reservados para isso.
Enquanto a rotina executa, novas teclas esperam o MRET (sem reentrância).

### Instrução do grupo 5: LDINC

```
LDINC rd, (rs1)      rd = MEM[rs1];  rs1 = rs1 + 4
```

* Formato tipo I no opcode `custom-0` (`0001011`), `funct3 = 000`, imediato ignorado (deve ser 0 no montador).
* Escreve **dois** registradores. No ciclo único o banco de registradores faz duas escritas na mesma instrução; no pipeline
  o estágio WB tem duas portas de escrita, e o `rs1 + 4` sai da ULA em EX e é encaminhado (forwarding) para as instruções seguintes
  (laços com LDINC consecutivos não geram stall).
* Se `rd == rs1`, **vale o dado lido da memória** (decisão do grupo; o enunciado não define). Se `rd = x0`, o `rs1` ainda é incrementado.
* Endereço desalinhado gera falha, como em `lw`.

### Cache (extra)

256 linhas, associativa por conjuntos (padrão 4 vias = 64 conjuntos, bloco de 16 B; 1 via = mapeamento direto), política de substituição
LRU ou FIFO, escrita write-through com no-write-allocate. A MMU decide o que passa pela cache (a área de periféricos nunca passa).

### Pipeline (extra)

5 estágios (IF, ID, EX, MEM, WB), forwarding EX/MEM→EX e MEM/WB→EX, stall de 1 ciclo em load-use, desvios resolvidos em EX com
predição "não tomado" (2 bolhas quando tomado). Interrupções esperam o pipeline esvaziar para manter o PC preciso.

### Modelo de tempo

Para comparar ciclo único e pipeline usamos períodos de clock **do modelo** (não medidos em hardware): estágios de 200/100/200/200/100 ps,
ou seja, 800 ps no ciclo único (soma) e 200 ps no pipeline (estágio mais lento). A RAM custa 1600 ps por acesso e a cache acerta dentro do estágio.
Assim a latência de memória é a mesma em tempo real nos dois processadores. `tempo = ciclos x período`.

## Montador

Aceita RV32I completo, `ldinc`, `mret`, pseudo-instruções (`li la mv not neg seqz snez j jr ret call beqz bnez bltz bgez blez bgtz bgt ble bgtu bleu nop`),
labels, comentários (`#`, `;`, `//`) e diretivas `.org .word .byte .string .asciz .ascii .space .align .equ`.
Também carrega `.hex` (uma palavra de 32 bits em hexadecimal por token, little-endian) e `.bin`.
