Status: ready-for-agent

# Nota de crédito no talão

## Problem Statement

Quem devolve uma venda feita no talão tem de emitir a nota de crédito no Novo documento e fica com um A4. O talão da devolução não traz o documento de origem, o motivo nem um sítio para o cliente assinar. O A4 ainda diz que o documento não serve de fatura. Uma nota de crédito do consumidor final é recusada por falta de nome e NIF, mesmo quando a fatura de origem foi passada a esse cliente.

## Solution

A nota de crédito continua a emitir-se só no Novo documento, sempre com documento de origem e motivo. Leva o mesmo cliente da fatura de origem, incluindo o consumidor final. Se a origem foi um talão (fatura simplificada ou fatura-recibo), a nota imprime-se em talão. Se a origem foi uma fatura, imprime-se em A4. Na primeira impressão saem duas vias: o original para o cliente e a segunda via para o estabelecimento, com a linha de assinatura. Os valores no papel são positivos. O papel traz o número da origem, o motivo e os elementos fiscais da fatura. Não traz a menção de documento que não serve de fatura. A gaveta não abre.

## User Stories

1. As a cashier, I want to issue a nota de crédito only from Novo documento, so that a devolução is never created from the payment screen.
2. As a cashier, I want the nota de crédito to require a documento de origem, so that it always corrects a real fatura, fatura simplificada or fatura-recibo.
3. As a cashier, I want the nota de crédito to refuse to issue when the motivo is empty, so that the paper does not leave the reason blank.
4. As a cashier, I want the motivo I typed to appear on the paper, so that the devolução states what changed.
5. As a cashier, I want the number of the documento de origem on the paper, so that the corrected sale can be identified.
6. As a cashier correcting a consumidor final ticket, I want the nota de crédito to keep that same cliente, so that I am not forced to invent a name and NIF.
7. As a cashier correcting a named customer, I want the nota de crédito to keep that customer's name and NIF from the origin, so that the buyer on the correction matches the original sale.
8. As a cashier, I want a nota de crédito of a fatura simplificada to print as a talão, so that the devolução uses the same paper as the sale.
9. As a cashier, I want a nota de crédito of a fatura-recibo to print as a talão, so that a settled named sale is corrected on the same paper.
10. As a cashier, I want the issue button to say that a ticket credit note will emit a talão, so that I know which paper is about to come out.
11. As a cashier, I want a nota de crédito of a fatura to print on A4, so that a debt invoice is not forced onto a roll.
12. As a cashier in back office, I want every nota de crédito on A4, so that the back office does not use the thermal printer.
13. As a customer, I want the first via marked as the original, so that I leave with the fiscal copy.
14. As a cashier, I want the second via kept at the establishment, so that the house has its own copy of the devolução.
15. As a customer, I want to sign only the establishment copy, so that my original stays the fiscal document.
16. As a cashier, I want the establishment copy to show "Assinatura do cliente" and a blank line after the motivo, so that the customer can sign the devolução on paper.
17. As a cashier, I want no signature stored in the system, so that the proof stays on the paper.
18. As a cashier, I want quantities, prices, tax and totals printed as positive amounts, so that the credit is expressed by the document type and not by a minus sign.
19. As a cashier, I want the talão titled nota de crédito, with the series number, the date, and Original or 2ª via, so that the paper is obviously a correction.
20. As a cashier, I want the talão to show who issued it, the lines, the VAT and the total, so that the correction has the same commercial content as the sale.
21. As a cashier, I want the ATCUD, the QR, the hash and the certified-program line on the nota de crédito, so that it carries the fiscal marks of a fatura.
22. As a cashier, I want the nota de crédito to use the fatura footer and not the non-invoice footer, so that it is not presented as a document that does not serve as an invoice.
23. As a cashier, I want the phrase "Este documento não serve de fatura" absent from both the talão and the A4, so that the retificative document is not disclaimed.
24. As a cashier, I want the cash drawer to stay closed when a nota de crédito prints, so that a correction does not open the till.
25. As a cashier reprinting an already issued nota de crédito, I want that copy marked as 2ª via, so that a later print is not a second original.
26. As a cashier reprinting the establishment copy, I want the signature line present, so that a lost house copy can be signed again.
27. As a cashier previewing the nota de crédito before leaving Novo documento, I want to see both vias, so that the original and the signed copy match what the printer will produce.
28. As a cashier whose origin was a talão, I want the thermal printer to cut two tickets on the first print, so that I can hand one over and keep the other.
29. As a cashier whose origin was a fatura, I want the A4 file to contain the original page and the establishment page, so that the signature line exists on the page that stays.
30. As a cashier, I want a nota de crédito of a document that is neither a fatura simplificada nor a fatura-recibo to stay on A4, so that only ticket sales follow the roll.

## Implementation Decisions

- The nota de crédito is issued only from Novo documento. Pagamento keeps issuing the settled sale (fatura simplificada or fatura-recibo) and the fatura. It does not create a nota de crédito.
- The documento de origem stays mandatory. The motivo is mandatory for a nota de crédito and is the notes already collected on that screen. An empty motivo blocks the issue.
- The nota de crédito does not demand a named customer with NIF. It keeps the cliente applied from the documento de origem, including the consumidor final. A fatura and a fatura-recibo still demand a named customer where they already did.
- Paper choice follows the origin. Fatura simplificada and fatura-recibo use the talão. A fatura, and any other origin, uses A4. Back office always uses A4, even when the origin was a talão.
- The first rendering, before any print has been recorded, contains two vias: the original, then the establishment copy. The signature block exists only on the establishment copy. A later print is a 2ª via.
- The signature block is the words "Assinatura do cliente" and a blank line, placed after the motivo. Nothing is persisted.
- Printed amounts for a nota de crédito are the absolute values of quantity, unit price, net, tax and total. The stored document is left as it was issued. This follows Despacho n.º 8632/2014: the printed document does not show negative amounts; the credit is the document type.
- Both vias show the origin number and the motivo. They show the issuer, the lines, the tax and the total, and the fiscal marks used by a fatura (ATCUD, QR, hash and the certified-program line). They do not show "Este documento não serve de fatura".
- The thermal printer sends two cuts on the first print of a nota de crédito and does not open the drawer, even if the document type is configured to open it.
- The issue button reads "Emitir talão" when the current origin is a fatura simplificada or a fatura-recibo, and "Emitir A4" otherwise. A draft still reads "Gravar".

## Testing Decisions

A good test checks the rule from the outside: which customer a nota de crédito accepts, which origin uses a talão, and that a printed amount is positive. It does not assert private layout widgets or printer bytes.

One seam: the credit-note paper rules. Prior art is the existing rule tests in the core test project. That seam already covers the named-customer exception, the ticket-versus-A4 choice, and positive paper amounts.

The two-via composition, the missing disclaimer, the motivo gate and the closed drawer are specified above and are not given a second seam.

## Out of Scope

- Tetos da fatura simplificada, NIF na fatura, regime do artigo 53.º, vendedor ambulante, guia de transporte, anulação de fatura and série comunicada. Those decisions stay in the glossary and are not part of this paper.
- Issuing a nota de crédito from pagamento.
- Capturing or storing a signature.
- Changing Angola or Moçambique credit-note rules.
- Reprinting a stack of identical originals. A reprint stays a 2ª via.

## Further Notes

The behavior in this spec is already in the working tree from the same conversation. An agent using this spec should compare the tree with these stories and close gaps, not reopen the paper design.

The legal basis for the positive amounts and for refusing "Este documento não serve de fatura" on a documento retificativo is Despacho n.º 8632/2014, points 1.2 and 2.2.6. The origin reference is point 1.4 of the same despacho. The signature line is an establishment proof, not a fiscal element.
