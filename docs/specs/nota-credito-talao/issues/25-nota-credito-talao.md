# 25: Nota de crédito no talão

**What to build:** A nota de crédito emite-se no Novo documento, com documento de origem e motivo, e com o cliente dessa fatura, incluindo o consumidor final. Se a origem foi talão, imprime-se em talão; se foi fatura, em A4. Na primeira impressão saem duas vias: o original para o cliente e a segunda via para o estabelecimento, com a linha de assinatura depois do motivo. Os valores no papel são positivos. Não aparece a menção de documento que não serve de fatura. A gaveta não abre.

**Blocked by:** None (can start immediately).

**Status:** ready-for-human

- [x] Sem motivo, a nota de crédito não emite.
- [x] A nota de crédito de um talão ao consumidor final emite sem pedir um NIF novo.
- [x] Origem em fatura simplificada ou fatura-recibo imprime talão; origem em fatura imprime A4.
- [x] A primeira impressão tem original e segunda via, e só a segunda tem «Assinatura do cliente».
- [x] O papel mostra o documento de origem, o motivo e valores positivos.
- [x] O papel não diz que o documento não serve de fatura.
- [x] A gaveta não abre.

## Answer

Regras em `PosDocumentRules` (NC sem NIF obrigatório, talão se origem FS/FR, montantes positivos). Novo documento exige motivo; 1.ª impressão original + 2.ª via com assinatura; gaveta fechada. Testes `CreditNotePaper*` 12/12.

**Worktree:** `.worktrees/ticket-25-nota-credito-talao` — branch `ticket/25-nota-credito-talao`

**Pendente humano:** smoke térmico/A4 em hardware. O checkout `dev` ainda tem WIP NC paralelo — merge só a partir desta worktree.