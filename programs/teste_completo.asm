# =====================================================================
#  Programa de teste - Simulador RISC-V (RV32I + LDINC) - Grupo 5
#  Usa: ULA (tipo R e I), lw/sw, desvios, jal/jalr (call/ret), LDINC,
#       VRAM (via sw), UART, interrupção externa (tecla 'I') e MRET.
#  Convenção: t5 e t6 (x30/x31) são reservados para a rotina de interrupção.
# =====================================================================
.equ VRAM,   0x80000
.equ UART,   0x9FC00
.equ IRQCTL, 0x9FC20
.equ N,      10

        j main                      # 0x000: pula para o programa principal

.org 0x100                          # vetor de interrupção (trecho fixo da RAM)
isr:    la   t6, irq_count
        lw   t5, 0(t6)
        addi t5, t5, 1
        sw   t5, 0(t6)              # irq_count++
        mret                        # devolve o fluxo ao programa principal

.org 0x200
main:   li   t0, IRQCTL
        li   t1, 1
        sw   t1, 0(t0)              # habilita a interrupção externa

# ---- 1) Bubble sort do vetor (lw/sw, slt/branches) ----
        la   s0, array
        li   s1, N
        addi s2, s1, -1             # passadas
outer:  blez s2, sorted
        mv   t0, s0
        mv   t1, s2
inner:  lw   t2, 0(t0)
        lw   t3, 4(t0)
        ble  t2, t3, noswap
        sw   t3, 0(t0)
        sw   t2, 4(t0)
noswap: addi t0, t0, 4
        addi t1, t1, -1
        bnez t1, inner
        addi s2, s2, -1
        j    outer

# ---- 2) Soma com LDINC (rd = MEM[rs1]; rs1 = rs1 + 4) ----
sorted: mv   a0, s0
        li   a1, 0
        li   t1, N
sumlp:  ldinc t2, (a0)
        add  a1, a1, t2
        addi t1, t1, -1
        bnez t1, sumlp
        mv   s4, a1                 # s4 = soma
        la   t0, array_end
        sub  t0, a0, t0             # 0 se o LDINC avançou o ponteiro corretamente
        la   t1, ldinc_ok
        sw   t0, 0(t1)

# ---- 3) Operações da ULA, resultados guardados na RAM ----
        la   s5, results
        li   t0, 0x0F0F
        li   t1, 0x00FF
        and  t2, t0, t1
        sw   t2, 0(s5)              # 0x000F
        or   t2, t0, t1
        sw   t2, 4(s5)              # 0x0FFF
        xor  t2, t0, t1
        sw   t2, 8(s5)              # 0x0FF0
        sub  t2, t1, t0
        sw   t2, 12(s5)             # 0x00FF - 0x0F0F
        slli t2, t1, 4
        sw   t2, 16(s5)             # 0x0FF0
        srli t2, t0, 4
        sw   t2, 20(s5)             # 0x00F0
        li   t3, -64
        srai t2, t3, 3
        sw   t2, 24(s5)             # -8
        srli t2, t3, 28
        sw   t2, 28(s5)             # 0xF
        slt  t2, t3, t1
        sw   t2, 32(s5)             # 1 (com sinal)
        sltu t2, t3, t1
        sw   t2, 36(s5)             # 0 (sem sinal)
        andi t2, t0, 0xFF
        sw   t2, 40(s5)             # 0x0F
        ori  t2, t1, 0x700
        sw   t2, 44(s5)             # 0x7FF
        xori t2, t1, -1
        sw   t2, 48(s5)             # ~0xFF
        slti t2, t3, 0
        sw   t2, 52(s5)             # 1
        sltiu t2, t1, 256
        sw   t2, 56(s5)             # 1
        li   t3, 3
        li   t2, 1
        sll  t2, t2, t3
        sw   t2, 60(s5)             # 8

# ---- 4) VRAM: texto e números (sempre com sw) ----
        li   s3, VRAM
        la   a0, msg1
        mv   a1, s3
        call print_str
        la   a0, msg2
        addi a1, s3, 80
        call print_str
        la   s6, array              # imprime o vetor já ordenado na linha 2
        addi s7, s3, 160
        li   s8, N
prtarr: lw   a0, 0(s6)
        call fmt3
        sw   a0, 0(s7)
        addi s6, s6, 4
        addi s7, s7, 4
        addi s8, s8, -1
        bnez s8, prtarr

        la   a0, msg3
        addi a1, s3, 240
        call print_str
        mv   a0, s4
        call fmt3
        sw   a0, 260(s3)            # soma na coluna 20 da linha 3

        la   a0, msg4
        addi a1, s3, 320
        call print_str
        la   t0, ldinc_ok
        lw   t0, 0(t0)
        li   a0, 0x20204B4F         # "OK  "
        beqz t0, okw
        li   a0, 0x4F525245         # "ERRO"
okw:    sw   a0, 344(s3)

        la   a0, msg5
        addi a1, s3, 400
        call print_str
        la   t0, irq_count
        lw   a0, 0(t0)
        call fmt3
        sw   a0, 424(s3)            # contagem de interrupções na coluna 24 da linha 5

# ---- 5) UART ----
        li   t0, UART
        li   t1, 70                 # 'F'
        sw   t1, 0(t0)
        li   t1, 73                 # 'I'
        sw   t1, 0(t0)
        li   t1, 77                 # 'M'
        sw   t1, 0(t0)
        li   t1, 10
        sw   t1, 0(t0)
        ecall                       # fim

# ---------------------------------------------------------------------
# print_str: copia palavras de a0 até uma palavra zero para a1 (VRAM)
print_str:
ps_lp:  lw   t0, 0(a0)
        beqz t0, ps_end
        sw   t0, 0(a1)
        addi a0, a0, 4
        addi a1, a1, 4
        j    ps_lp
ps_end: ret

# fmt3: a0 (0..999) -> a0 = palavra com "CDU " em ASCII (zeros à esquerda viram espaço)
fmt3:   li   t0, 0
        li   t3, 100
f_h:    blt  a0, t3, f_hd
        sub  a0, a0, t3
        addi t0, t0, 1
        j    f_h
f_hd:   li   t1, 0
        li   t3, 10
f_t:    blt  a0, t3, f_td
        sub  a0, a0, t3
        addi t1, t1, 1
        j    f_t
f_td:   addi a0, a0, 48
        li   a2, 32
        beqz t0, f_c
        addi a2, t0, 48
f_c:    li   a3, 32
        bnez t1, f_d
        beqz t0, f_e
f_d:    addi a3, t1, 48
f_e:    slli a3, a3, 8
        slli t4, a0, 16
        or   a2, a2, a3
        or   a2, a2, t4
        li   t2, 32
        slli t2, t2, 24
        or   a0, a2, t2
        ret

# ---------------------------------------------------------------------
.org 0x800
array:     .word 42, 7, 93, 15, 3, 68, 21, 54, 9, 30
array_end:
irq_count: .word 0
ldinc_ok:  .word 0xFFFFFFFF
results:   .space 64
msg1:      .string "Simulador RISC-V RV32I - Grupo 5 (instrucao LDINC)"
.align 2
           .word 0
msg2:      .string "Vetor ordenado (bubble sort):"
.align 2
           .word 0
msg3:      .string "Soma via LDINC = "
.align 2
           .word 0
msg4:      .string "Ponteiro avancou 4*N: "
.align 2
           .word 0
msg5:      .string "Interrupcoes recebidas: "
.align 2
           .word 0
