# 09: Série com código AT

**What to build:** Com o módulo fiscal presente, em Portugal, a fatura, a fatura simplificada, a fatura-recibo, a nota de crédito, o recibo e a guia só se emitem se a série tiver código AT. Sem o módulo, a emissão local mantém-se e o arranque continua a avisar.

**Blocked by:** None (can start immediately).

**Status:** resolved

- [x] Com o módulo fiscal, esses documentos são recusados se a série não tiver código AT.
- [x] Com o módulo fiscal e a série comunicada, a emissão segue e o ATCUD usa esse código.
- [x] Sem o módulo, a emissão local não é recusada por falta de código AT.
- [x] Sem o módulo, a faixa de séries por comunicar mantém-se no arranque.

## Answer

Regra pura `FiscalSeriesAtRules` (Portugal + `IFiscalModule.IsAvailable`): bloqueia FT, FS, FR, NC, RC e guias (GR/GT/GA/GC/GD) quando a série activa não tem `ATDocCodeValidationSeries`. Integrada em `PosDocumentService` (liquidação e `IssueDocumentAsync`, excepto rascunhos) e `LocalReceiptEmission.PayAsync`. Recusa com texto «não foi comunicada» (já tratado no POS/Novo documento). ATCUD continua a ser atribuído no domínio com o código da série.

**Ficheiros:** `LogicPOS.Core/Fiscal/FiscalSeriesAtRules.cs`, `LogicPOS.Core/FrontOffice/PosDocumentService.cs`, `LogicPOS.Core/BackOffice/LocalReceiptEmission.cs`, `tests/LogicPOS.Core.Tests/Fiscal/FiscalSeriesAtRulesTests.cs`, `tests/LogicPOS.Core.Tests/Fiscal/FiscalSeriesAtIssueTests.cs`

**Testes:** `dotnet test tests/LogicPOS.Core.Tests/LogicPOS.Core.Tests.csproj -c Debug --filter FullyQualifiedName~FiscalSeriesAt`

**Branch/worktree:** `ticket/09-serie-codigo-at` em `.worktrees/ticket-09-serie-codigo-at`