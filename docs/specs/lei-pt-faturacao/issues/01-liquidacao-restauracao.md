# 01: Liquidação na restauração

**What to build:** No pagamento, em restauração e no café, uma venda liquidada até 100 € sai em fatura simplificada. Acima de 100 € sai em fatura-recibo, mesmo ao consumidor final, sem exigir nome nem NIF. O botão Fatura emite uma fatura em dívida e não diz que o pagamento foi efetuado.

**Blocked by:** None (can start immediately).

**Status:** resolved

- [x] Em restauração, o Ok até 100 € emite fatura simplificada.
- [x] Em restauração, o Ok acima de 100 € emite fatura-recibo ao consumidor final.
- [x] No café o teto é o mesmo.
- [x] O botão Fatura emite fatura, que fica em dívida.
- [x] A fatura não mostra a mensagem de pagamento efetuado.

## Answer

Regra pura `PosDocumentRules.ResolveSettledSaleDocumentType` (modo `restaurant`/`cafe` + total → FS até 100 €, FR acima). Ecrã de pagamento escolhe o tipo no Ok, remove recusa de FR ao consumidor final, e o botão Fatura usa `IssueDocumentAsync` (FT sem liquidação, diálogo sem «Pagamento efetuado»).

Ficheiros: `LogicPOS.Core/FrontOffice/PosDocumentService.cs`, `LogicPOS.Core/Cloud/FrontOfficeServices.cs`, `LogicPOS.App/Views/PaymentWindow.axaml.cs`, `tests/LogicPOS.Core.Tests/Finance/SettledSaleDocumentTypeTests.cs`.