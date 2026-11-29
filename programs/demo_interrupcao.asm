# Demonstração interativa: o laço principal conta e mostra "Contagem" na VRAM;
# cada vez que a tecla 'I' é pressionada a rotina de interrupção incrementa "Teclas I".
# Roda até ser interrompido manualmente (não termina sozinho).
.equ VRAM,   0x80000
.equ IRQCTL, 0x9FC20

        j main
.org 0x100
isr:    la   t6, irqs
        lw   t5, 0(t6)
        addi t5, t5, 1
        sw   t5, 0(t6)
        mret

.org 0x200
main:   li   s3, VRAM
        li   t0, IRQCTL
        li   t1, 1
        sw   t1, 0(t0)
        la   a0, msg1
        mv   a1, s3
        call print_str
        la   a0, msg2
        addi a1, s3, 160
        call print_str
        la   a0, msg3
        addi a1, s3, 320
        call print_str
        li   s4, 0                  # contador do laço principal (0..999)
loop:   mv   a0, s4
        call fmt3
        sw   a0, 336(s3)            # linha 4, coluna 16
        la   t0, irqs
        lw   a0, 0(t0)
        call fmt3
        sw   a0, 176(s3)            # linha 2, coluna 16
        addi s4, s4, 1
        li   t0, 1000
        blt  s4, t0, loop
        li   s4, 0
        j    loop

print_str:
ps_lp:  lw   t0, 0(a0)
        beqz t0, ps_end
        sw   t0, 0(a1)
        addi a0, a0, 4
        addi a1, a1, 4
        j    ps_lp
ps_end: ret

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

.org 0x800
irqs:  .word 0
msg1:  .string "Demo de interrupcao externa - pressione a tecla I"
.align 2
       .word 0
msg2:  .string "Teclas I: "
.align 2
       .word 0
msg3:  .string "Contagem: "
.align 2
       .word 0
