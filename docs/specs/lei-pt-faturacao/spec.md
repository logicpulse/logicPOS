Status: ready-for-agent

# Faturação alinhada com a lei portuguesa

## Problem Statement

O posto certificado em Portugal liquida uma venda sempre como fatura simplificada, sem olhar para o valor nem para o tipo de operação. Uma mesa de restauração acima de 100 € sai em fatura simplificada. A fatura-recibo é recusada ao consumidor final por falta de NIF. O 999999990 pode aparecer na face da fatura. A guia de transporte circula sem código da AT. Uma fatura já emitida anula-se mesmo quando já tem recibo ou nota de crédito. Com o módulo fiscal presente, o documento sai na mesma se a série ainda não tiver código AT.

## Solution

A liquidação escolhe o documento dentro do artigo 40.º do CIVA. O teto é o total da fatura. Restauração, café e estacionamento ficam nos 100 €. Os 1000 € só existem num modo de retalho, com todas as linhas na classe Produtos, a quem não é sujeito passivo. Na dúvida, 100 €. Acima do teto que se aplique, a venda liquidada sai em fatura-recibo, mesmo ao consumidor final. O NIF desse cliente só entra se ele o pedir. O 999999990 fica no SAF-T e no QR. Quem passou de 100 000 € marca a obrigação da guia, e sem código da AT os bens não saem. A anulação só cabe numa fatura sem recibo, sem nota de crédito e sem estado faturado. Com o módulo fiscal presente, não há emissão sem código AT na série.

## User Stories

1. As a cashier in restauração, I want a settled sale up to 100 € to be a fatura simplificada, so that a meal inside the cap stays a simplified invoice.
2. As a cashier in restauração, I want a settled sale above 100 € to be a fatura-recibo, so that the meal is not forced into a simplified invoice.
3. As a cashier in a café, I want the same 100 € cap, so that a café is treated as a service.
4. As a cashier, I want articles seeded as Produtos in restauração, café or estacionamento to stay under the 100 € cap, so that the class of the article does not turn a service into a goods sale.
5. As a cashier in a retail mode (loja, padaria, talho, roupa, ferragens, sapatos or peixe), I want a goods-only sale to a person who is not a sujeito passivo to allow a fatura simplificada up to 1000 €, so that the retailer cap is available.
6. As a cashier, I want one line that is not Produtos to drop that invoice to 100 €, so that a mixed sale cannot use the retailer cap.
7. As a cashier, I want a doubtful sale to use the 100 € cap, so that the simplified invoice is never issued outside the article.
8. As a cashier, I want the cap to be the invoice total, so that a single expensive line is not judged alone.
9. As a company marked with the regime do artigo 53.º, I want a fatura simplificada with no 100 € or 1000 € cap, so that the exemption regime is honored.
10. As a company that is not marked with that regime, I want the normal caps, so that a line exemption reason does not lift the cap by itself.
11. As a company marked vendedor ambulante, I want a goods-only sale to a person who is not a sujeito passivo to allow 1000 € outside restauração, café and estacionamento, so that an itinerant vendor is covered.
12. As a cashier in restauração, café or estacionamento, I want the 100 € cap to remain even when the company is marked vendedor ambulante, so that a meal does not become a 1000 € simplified invoice.
13. As a cashier, I want a NIF starting with 5 or 6 to mark the buyer as sujeito passivo, so that a company or public body leaves the 1000 € path.
14. As a cashier, I want a consumidor final and a singular-person NIF to stay off that mark, so that a private customer can still use the retailer cap.
15. As a cashier, I want the optional field NIF na fatura on pagamento and on Novo documento, so that a customer can ask for their NIF without a customer file.
16. As a cashier, I want an empty NIF na fatura to leave the face of the invoice without a NIF, so that the generic 999999990 is not printed.
17. As a cashier, I want 999999990 only in the SAF-T and the QR, so that the face of the invoice shows "Consumidor final" or no NIF.
18. As a cashier, I want a singular NIF typed in that field to print and to keep the current cap, so that asking for a personal NIF does not change the document type by itself.
19. As a cashier, I want a NIF starting with 5 or 6, up to 100 €, to stay a fatura simplificada that shows that NIF, so that a small company sale still fits the lower cap.
20. As a cashier, I want a company NIF above the cap to wait for a cliente with name, address and that same NIF before a fatura-recibo, so that the full invoice has the elements the law requires.
21. As a company in the regime do artigo 53.º, I want a fatura simplificada with a company NIF at any amount, so that the missing cap still carries the buyer's NIF.
22. As a cashier, I want a fatura-recibo for a consumidor final without a NIF, so that the current refusal "exige um cliente com nome e NIF" is gone.
23. As a cashier pressing Fatura, I want a fatura that stays in dívida, so that the button is not a settled sale.
24. As a cashier pressing Fatura, I want no message that payment was made, so that a fatura is not described as paid.
25. As a cashier in estacionamento, I want the payment ticket to close the sale without an invoice, so that the stay can end on the proof of payment.
26. As a cashier in estacionamento, I want a fatura simplificada only when someone asks, and only up to 100 €, so that a requested invoice still respects the service cap.
27. As a cashier in estacionamento, I want an amount above 100 € that someone asks to invoice to become a fatura-recibo, so that the request does not break the cap.
28. As a company that did not pass 100 000 € last year, I want a guia de transporte to print without waiting for an AT code, so that the communication duty is not imposed on everyone.
29. As a company marked as obliged to communicate transport documents, I want the guia to circulate only with the AT code and a start time after the communication, so that a control does not treat the document as unissued.
30. As that same company, I want no circulation while offline, so that a missing code does not leave with the goods.
31. As a cashier, I want to anular a FT, FS or FR only with a motivo, and only when it has no recibo, no nota de crédito and no estado faturado, so that a used invoice is corrected by a nota de crédito instead.
32. As a cashier, I want the anulado number to stay in the series, so that the sequence is not deleted.
33. As a cashier, I want a draft to be deleted rather than anulado, so that an unissued draft does not occupy a fiscal number.
34. As a cashier on a post with the fiscal module, I want FT, FS, FR, nota de crédito, recibo and guia refused when the series has no AT code, so that the ATCUD is real.
35. As a cashier on the edição pública, without the fiscal module, I want local issue to continue and the startup warning to remain, so that the GitHub build is not blocked.
36. As a cashier, I want the same caps and the same NIF rules in Novo documento as in pagamento, so that choosing the type by hand cannot emit a fatura simplificada outside the cap.
37. As a cashier in Novo documento, I want a fatura simplificada outside the cap to be refused, so that the screen does not silently switch the type I chose.
38. As a cashier in Novo documento, I want a fatura-recibo to be allowed for the consumidor final, so that the explicit choice matches the payment screen.

## Implementation Decisions

- The cap is decided from the invoice total, the modo de operação, the article class of every line, the buyer, and two marks on the ficha da empresa: regime do artigo 53.º and vendedor ambulante.
- Retail modes for the 1000 € path are loja, padaria, talho, roupa, ferragens, sapatos and peixe. Restauração, café and estacionamento are service modes at 100 €. Any other mode, or any uncertainty, uses 100 €.
- A line counts as goods only in the class Produtos. Serviço, Outro, Imposto and Imposto Especial de Consumo drop the invoice to 100 €.
- Sujeito passivo is a NIF that starts with 5 or 6. A singular NIF does not. There is no separate field, and the commercial customer type Empresa is not the test. An empresário em nome individual is not detected.
- NIF na fatura is an optional field on pagamento and on Novo documento. It does not create a cliente. Empty means the face has no NIF. The stored consumidor final may keep 999999990 for the SAF-T and the QR.
- Above the applicable cap, pagamento issues a fatura-recibo for a settled sale. The Fatura button still issues a fatura in dívida and must not say that payment was made.
- A company NIF above the cap does not issue until a cliente with name, address and that NIF is chosen. Under the regime do artigo 53.º the simplified invoice remains available at any amount and still shows that NIF.
- Estacionamento closes on the payment ticket. A requested invoice then follows the 100 € rule.
- The transport obligation is a mark on the ficha da empresa for turnover above 100 000 € in the previous year. The ordinary offline case does not use the telephone contingency or the fifth business day.
- Anulação sets the issued document to anulado with a motivo and keeps the number. It is refused when a recibo, a nota de crédito or the estado faturado already exists.
- With the fiscal module present, issue of FT, FS, FR, nota de crédito, recibo and guia requires the series AT code. Without the module, issue continues and the existing startup warning stays.
- Novo documento uses the same cap. A chosen fatura simplificada outside the cap is refused. It is not rewritten into a fatura-recibo.

## Testing Decisions

A good test feeds the sale (mode, classes, total, NIF, company marks) and asserts the document that comes out, or the refusal. It does not open a window.

One seam: the rule that chooses or refuses the document. Prior art is the credit-note paper rule tests. The same style covers the caps, the sujeito passivo, the artigo 53.º and ambulante marks, the anulação guard, and the series block when the fiscal module is present.

Printer output, the SAF-T file and the QR payload are not a second seam. The rule's result is the contract those surfaces must follow.

## Out of Scope

- The paper of the nota de crédito, already specified in `.scratch/nota-credito-talao/spec.md`.
- Código-postal, the manual triage (copy, PIN, VIES, article code, receipt number, partial payment, MB Way) and the postal catalog.
- Inventing a turnover calculation. The transport mark is set on the company; the app does not compute last year's turnover.
- The telephone contingency and the fifth business day.

## Further Notes

These decisions are in the glossary and are not yet what the payment screen does. Pagamento in Portugal still forces a fatura simplificada, and a fatura-recibo still demands a name and NIF.

Legal anchors: CIVA artigo 40.º, n.ºs 1 a 3, redação do Decreto-Lei n.º 35/2025; CIVA artigo 36.º, n.º 5, alínea a), and n.º 16; Despacho n.º 8632/2014 is not the cap rule. Transport communication follows the AT FAQ: the code exists only when communication precedes the start time, and the duty applies above 100 000 €.
