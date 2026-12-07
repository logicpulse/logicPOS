# 06: Estacionamento fecha com talão

**What to build:** No estacionamento, o talão de pagamento fecha a venda e não emite fatura. Se alguém pedir fatura, até 100 € sai fatura simplificada; acima disso sai fatura-recibo.

**Blocked by:** 01 — Liquidação na restauração

**Status:** resolved

- [x] Fechar a estadia emite o talão de pagamento e não emite documento fiscal.
- [x] Um pedido de fatura até 100 € emite fatura simplificada.
- [x] Um pedido de fatura acima de 100 € emite fatura-recibo.

## Answer

Modo `parking`: Ok imprime `PrintParkingPaymentTicketAsync` sem documento fiscal; botão Fatura marca pedido de fatura e Ok emite FS/FR com teto de serviço (100 €). `ClosesWithPaymentTicketOnly` + estacionamento em `UsesServiceModeCap`.

Ficheiros: `PaymentWindow.axaml.cs`, `FrontOfficePrinting.cs`, `PosDocumentRules`.