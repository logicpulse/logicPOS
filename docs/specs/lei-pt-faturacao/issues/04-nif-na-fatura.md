# 04: NIF na fatura

**What to build:** No pagamento e no Novo documento há um campo opcional NIF na fatura, sem criar ficha de cliente. Vazio, a face da fatura não leva NIF. O 999999990 não se imprime: fica no SAF-T e no QR. Um NIF de pessoa singular imprime-se e o teto mantém-se. Um NIF iniciado por 5 ou por 6 trata o adquirente como sujeito passivo: até 100 € sai fatura simplificada com esse NIF; acima do teto, a liquidação espera um cliente com nome, morada e o mesmo NIF.

**Blocked by:** 01 — Liquidação na restauração

**Status:** resolved

- [x] O campo existe no pagamento e no Novo documento e não cria cliente.
- [x] Vazio, a face não mostra NIF nem 999999990.
- [x] O 999999990 do consumidor final continua disponível para o SAF-T e para o QR.
- [x] Um NIF de pessoa singular imprime-se sem mudar o teto.
- [x] Um NIF iniciado por 5 ou por 6, acima do teto, não emite até haver cliente com nome, morada e esse NIF.

## Answer

Campo NIF no pagamento e Novo documento alimenta `ResolveBuyerFiscalNumberForCap` e `ResolveInvoiceFaceFiscalNumber`. Impressão térmica usa `ThermalCustomerFiscalNumber` (omite 999999990 na face). Emissão grava NIF pedido no instante do documento; consumidor final mantém 999999990 para fiscal. `ValidateCompanyBuyerForSettledSale` bloqueia FR acima do teto sem cliente completo.

Ficheiros: `PosDocumentRules`, `PaymentWindow`, `IssueSimplifiedInvoiceAsync`, `ThermalInvoiceRenderer`, `LocalThermalPrintSource`.