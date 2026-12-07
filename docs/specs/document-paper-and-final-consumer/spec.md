# Papel do documento — FS/FR on the ticket, FT on A4, credit note matches the source

Status: ready-for-agent

Covers U-18.

## Problem Statement

The print route changed and was not closed: simplified invoices and invoice-receipts should use the thermal ticket, and a full invoice should use A4. A credit note uses the same paper as the document it credits. A full invoice must not be started for Consumidor final.

## Solution

FS and FR print on the thermal ticket. An FT prints on A4 from the listing and from preview. A credit note prints on the same paper as its source. The FT action does not open when the buyer is Consumidor final. The operator is told why, in Portuguese.

## User Stories

1. As an operator issuing an FS, I want the thermal ticket, so that the counter copy matches a simplified invoice.
2. As an operator issuing an FR, I want the thermal ticket, so that an invoice-receipt matches the FS.
3. As an operator printing a credit note, I want the same paper as the source document, so that a ticket credit stays a ticket and an A4 credit stays A4.
4. As an operator printing an FT, I want A4 from the listing and from preview.
5. As an operator with Consumidor final selected, I want FT refused before it opens, so that a full invoice is not issued to the final consumer.
6. As an operator with a named customer, I want FT to open, so that a real buyer can still receive one.
7. As an operator, I want a reprint to use the same paper as the first print, so that a second copy does not change size.
8. As an operator, I want the 2.ª via mark to stay on the thermal ticket, so that this paper rule does not remove it.

## Implementation Decisions

- FS and FR are thermal. FT is A4. A credit note copies the paper of its source, not the type code alone. No per-printer override in this change.
- The FT entry point checks the buyer before creating a document. Consumidor final is the existing final-consumer customer, including NIF 999999990.
- Reprint uses the same choice. It does not inspect the printer name.
- Portal preview of those types follows the same paper when the portal renders them. The portal must not send an FT for Consumidor final.

## Testing Decisions

- Assert FS, FR and FT paper from document type, credit-note paper from the source document, and the FT guard from the buyer. Not from a printer driver.
- FS/FR produce the thermal render. FT produces the A4 render. A credit note produces the render of its source paper.
- Consumidor final cannot start an FT. A named customer can.
- Prior art: thermal render tests and document-type rules.

## Out of Scope

- A new paper size, a drawer, or ATCUD layout. Those already shipped.
- Partial payment.

## Further Notes

FS and FR stay on the thermal ticket and FT stays on A4. On 2026-12-02 the credit note was decided to follow the paper of its source, including an FS or FR that was issued on A4.
