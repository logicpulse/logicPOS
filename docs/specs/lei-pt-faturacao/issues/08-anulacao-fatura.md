# 08: Anulação de fatura

**What to build:** Uma fatura, fatura simplificada ou fatura-recibo já emitida só passa a anulada com motivo, e só quando não tem recibo, nota de crédito nem estado faturado. O número mantém-se na série. Devolução ou desconto faz-se por nota de crédito. O rascunho apaga-se.

**Blocked by:** None (can start immediately).

**Status:** resolved

- [x] Anular sem motivo é recusado.
- [x] Anular com recibo, nota de crédito ou estado faturado é recusado.
- [x] A anulação válida deixa o documento anulado e o número na série.
- [x] Um rascunho apaga-se em vez de ficar anulado.

## Answer

Guarda pura `InvoiceCancellationGuard` (motivo obrigatório; FT/FS/FR bloqueados com recibo, NC ou estado `F`; rascunho fora do fluxo de anulado). `PosDocumentService.CancelDocumentAsync` consulta recibos (`Payments`/`Receipt`) e NC filhas antes de marcar `Status = A` — o `Number` não muda.

**Ficheiros:** `LogicPOS.Core/FrontOffice/InvoiceCancellationGuard.cs`, `LogicPOS.Core/FrontOffice/PosDocumentService.cs`, `tests/LogicPOS.Core.Tests/FrontOffice/InvoiceCancellationGuardTests.cs`

**Worktree:** `C:\SVN\logicPOS-api-integration\wt-lei-pt-08` — branch `ticket/lei-pt-08-anulacao`