# 07: Guia de transporte e código da AT

**What to build:** Na ficha da empresa, quem teve volume de negócios acima de 100 000 € no ano anterior marca a obrigação de comunicar a guia. Com a marcação, a guia só circula com o código da AT e com hora de início posterior à comunicação. Sem rede, os bens não saem. Sem a marcação, a guia imprime-se sem esperar pelo código.

**Blocked by:** None (can start immediately).

**Status:** resolved

- [x] Sem a marcação, a guia imprime-se e pode acompanhar os bens sem código da AT.
- [x] Com a marcação, a guia não circula sem o código da AT.
- [x] A hora de início é posterior à comunicação.
- [x] Sem rede, a marcação impede a saída dos bens.

## Answer

Regra pura `TransportGuideCirculationRules` + leitura do parâmetro `COMPANY_COMMUNICATE_TRANSPORT_DOCUMENTS` (marca manual na ficha). Emissão/impressão de guias em Portugal consultam `TransportGuideCirculationGate`; offline (`UseCloud` falso) recusa emitir; impressão recusa sem código AT ou com hora de expedição anterior à comunicação (auditoria AT).

**Branch/worktree:** `ticket/07-guia-codigo-at` em `.worktrees/ticket-07-guia-codigo-at`

**Ficheiros principais:**
- `LogicPOS.Core/Fiscal/TransportGuideCirculationRules.cs`
- `LogicPOS.Core/Fiscal/TransportGuideCirculationGate.cs`
- `LogicPOS.Core/Fiscal/CompanyFiscalMarkTokens.cs`
- `tests/LogicPOS.Core.Tests/Fiscal/TransportGuideCirculationRulesTests.cs`
- `LogicPOS.Core/FrontOffice/PosDocumentService.cs` (emissão offline)
- `LogicPOS.App/Hardware/FrontOfficePrinting.cs`, `LogicPOS.App/Views/DocumentsListing.axaml.cs` (impressão)
- `LogicPOS.Core/BackOffice/BackOfficeListingService.cs`, `db_seeds/pt/preferenceparameters.json`, `Resx.pt-PT.resx`