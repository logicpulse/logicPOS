# Papel do documento — FS/FR on the ticket, credit notes and FT on A4

Status: ready-for-agent

Covers U-18.

## Problem Statement

The print route changed and was not closed: simplified invoices and invoice-receipts should use the thermal ticket, while a credit note of those documents and a full invoice should use A4. A full invoice must not be started for Consumidor final.

## Solution

FS and FR print on the thermal ticket. A credit note whose source is FS or FR, and an FT, print on A4 from the listing and from preview. The FT action does not open when the buyer is Consumidor final. The operator is told why, in Portuguese.

## User Stories

1. As an operator issuing an FS, I want the thermal ticket, so that the counter copy matches a simplified invoice.
2. As an operator issuing an FR, I want the thermal ticket, so that an invoice-receipt matches the FS.
3. As an operator printing a credit note of an FS or FR, I want A4, so that the credit note is not a second thermal ticket.
4. As an operator printing an FT, I want A4 from the listing and from preview.
5. As an operator with Consumidor final selected, I want FT refused before it opens, so that a full invoice is not issued to the final consumer.
6. As an operator with a named customer, I want FT to open, so that a real buyer can still receive one.
7. As an operator, I want a reprint to use the same paper as the first print, so that a second copy does not change size.
8. As an operator, I want the 2.ª via mark to stay on the thermal ticket, so that this paper rule does not remove it.

## Implementation Decisions

- Paper follows document type: FS and FR thermal; NC of FS/FR and FT are A4. No per-printer override in this change.
- The FT entry point checks the buyer before creating a document. Consumidor final is the existing final-consumer customer, including NIF 999999990.
- Reprint uses the same choice. It does not inspect the printer name.
- Portal preview of those types follows the same paper when the portal renders them. The portal must not send an FT for Consumidor final.

## Testing Decisions

- Assert the paper choice from document type and the FT guard from the buyer, not from a printer driver.
- FS/FR produce the thermal render. NC and FT produce the A4 render.
- Consumidor final cannot start an FT. A named customer can.
- Prior art: thermal render tests and document-type rules.

## Out of Scope

- A new paper size, a drawer, or ATCUD layout. Those already shipped.
- Partial payment.

## Further Notes

This locks the 27-11 rule that was still marked as needing a decision.
