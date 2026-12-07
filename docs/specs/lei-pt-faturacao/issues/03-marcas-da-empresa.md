# 03: Marcas da empresa

**What to build:** Na ficha da empresa, o regime do artigo 53.º tira o teto de 100 € e de 1000 € à fatura simplificada. A marcação de vendedor ambulante abre os 1000 € numa venda só de Produtos a quem não é sujeito passivo, fora da restauração, do café e do estacionamento. Sem a marcação, esses tetos normais mantêm-se. Restauração, café e estacionamento ficam nos 100 € mesmo com a marcação de ambulante.

**Blocked by:** 01 — Liquidação na restauração

**Status:** resolved

- [x] Com o regime do artigo 53.º marcado, a fatura simplificada não tem teto de valor.
- [x] Sem essa marcação, os tetos de 100 € e 1000 € mantêm-se.
- [x] O motivo de isenção de uma linha não marca o regime.
- [x] Com vendedor ambulante, fora dos modos de serviço, uma venda só de Produtos a quem não é sujeito passivo vai até 1000 €.
- [x] Restauração, café e estacionamento ficam nos 100 € mesmo com essa marcação.

## Answer

Tokens `COMPANY_REGIME_ARTIGO_53` e `COMPANY_VENDEDOR_AMBULANTE` em `CompanyFiscalMarkTokens` + leitura `CompanyFiscalMarks`/`ICompanyFiscalMarkService`; ensure no BO Parâmetros da Empresa. Regra no `SettledSaleContext`. Motivo de isenção de linha não altera marcas.

Ficheiros: `LogicPOS.Core/Fiscal/*`, `CompanyFiscalMarkService.cs`, `BackOfficeListingService.cs`, testes.