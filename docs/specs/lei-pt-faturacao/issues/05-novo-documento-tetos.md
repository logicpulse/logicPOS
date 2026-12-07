# 05: Novo documento e os tetos

**What to build:** No Novo documento os tetos são os mesmos do pagamento. Quem escolhe fatura simplificada fora do teto é recusado, sem o documento ser convertido noutro tipo. A fatura-recibo pode sair para o consumidor final. A fatura continua a ser dívida.

**Blocked by:** 01 — Liquidação na restauração

**Status:** resolved

- [x] Uma fatura simplificada dentro do teto emite.
- [x] Uma fatura simplificada fora do teto é recusada e não se transforma em fatura-recibo.
- [x] Uma fatura-recibo ao consumidor final emite sem exigir NIF.
- [x] Uma fatura emitida neste ecrã fica em dívida.

## Answer

`NewDocumentWindow.IssueAsync`: com métodos de pagamento (liquidação), `CanIssueSimplifiedInvoice` recusa FS fora do teto; sem reescrita para FR. `RequiresNamedCustomer` mantém FR ao consumidor final. FT sem liquidação inalterada.

Ficheiros: `NewDocumentWindow.axaml.cs`, `PosDocumentRules`, `NewDocumentLine.ClassAcronym`.