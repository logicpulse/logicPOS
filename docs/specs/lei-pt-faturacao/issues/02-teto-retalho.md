# 02: Teto de retalho

**What to build:** Numa loja, padaria, talho, roupa, ferragens, sapatos ou peixe, a fatura simplificada pode ir até 1000 € quando todas as linhas são Produtos e o cliente não é sujeito passivo. Uma linha que não seja Produto, um NIF iniciado por 5 ou por 6, ou uma dúvida, baixam essa fatura para 100 €. Acima do teto que se aplique, a venda liquidada sai em fatura-recibo.

**Blocked by:** 01 — Liquidação na restauração

**Status:** resolved

- [x] Uma venda só de Produtos a quem não é sujeito passivo, até 1000 €, sai em fatura simplificada nesses modos.
- [x] Uma linha que não seja Produto baixa o teto para 100 €.
- [x] Um NIF iniciado por 5 ou por 6 baixa o teto para 100 €.
- [x] Na dúvida o teto é 100 €.
- [x] Acima do teto aplicável, o Ok emite fatura-recibo.

## Answer

`PosDocumentRules.SettledSaleContext` + `ResolveSimplifiedInvoiceCap` / `ResolveSettledSaleDocumentType`: modos de retalho, linhas classe `P`, sujeito passivo (NIF 5/6), dúvida → 100 €; 1000 € só no caminho de bens. Pagamento passa classes do ticket e NIF do campo.

Ficheiros: `LogicPOS.Core/FrontOffice/PosDocumentService.cs` (`PosDocumentRules`), `PosArticle`/`PosTicketLine`/`PosCatalogService`, `PaymentWindow.axaml.cs`, `SettledSaleDocumentTypeTests.cs`.