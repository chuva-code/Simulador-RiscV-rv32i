# Programa de teste de cache e LDINC (não é o benchmark do professor, que ainda não foi entregue).
#  fase 1: preenche um vetor de 1024 palavras (4 KB)
#  fase 2: 8 passadas somando o vetor com LDINC        -> boa localidade espacial
#  fase 3: acesso com passo de 1 KB (16 posições)      -> todas caem no mesmo conjunto (conflitos)
#  fase 4: soma de dois vetores, 4 passadas            -> dois fluxos de leitura
.equ BUF,  0x4000
.equ BUF2, 0x6000
.equ LEN,  1024

        li   s0, BUF
        li   s1, LEN
        mv   t0, s0
        li   t1, 0
fill:   sw   t1, 0(t0)
        addi t0, t0, 4
        addi t1, t1, 1
        blt  t1, s1, fill

        li   s2, 8
pass:   mv   a0, s0
        li   t1, LEN
        li   a1, 0
sum:    ldinc t2, (a0)
        add  a1, a1, t2
        addi t1, t1, -1
        bnez t1, sum
        addi s2, s2, -1
        bnez s2, pass

        li   s2, 64
conf:   mv   t0, s0
        li   t1, 4                  # 4 posições espaçadas de 1 KB
cf2:    lw   t2, 0(t0)
        add  a1, a1, t2
        addi t0, t0, 1024
        addi t1, t1, -1
        bnez t1, cf2
        addi s2, s2, -1
        bnez s2, conf

        li   s3, BUF2
        mv   t0, s3
        li   t1, 0
fill2:  sw   t1, 0(t0)
        addi t0, t0, 4
        addi t1, t1, 1
        blt  t1, s1, fill2

        li   s2, 4
pass2:  mv   a0, s0
        mv   a2, s3
        li   t1, LEN
sum2:   ldinc t2, (a0)
        lw   t3, 0(a2)
        add  a1, a1, t2
        add  a1, a1, t3
        addi a2, a2, 4
        addi t1, t1, -1
        bnez t1, sum2
        addi s2, s2, -1
        bnez s2, pass2

        li   t0, 0x80000            # mostra o resultado (a1) na VRAM como número hexadecimal bruto
        sw   a1, 0(t0)
        ecall
