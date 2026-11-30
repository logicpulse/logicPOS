# Cloud — Desativado is not deleted

Status: ready-for-agent

Covers U-23.

## Problem Statement

On the Avalonia cloud listing, Desativado writes IsDeleted. Mostrar desativados then lists logically deleted rows. Inactive and deleted are not the same, and the portal does not treat them as the same.

## Solution

Desativado sets the inactive flag only. It does not set logical delete. Mostrar desativados lists inactive rows. Deleted rows stay on the deleted view, if that view exists.

## User Stories

1. As a cloud user, I want Desativado to hide a row from the normal list without deleting it, so that I can turn it back on.
2. As a cloud user, I want Mostrar desativados to show inactive rows, not deleted ones.
3. As a cloud user, I want a deleted row to stay deleted, so that Desativado is not another word for delete.
4. As a cloud user, I want to activate an inactive row again, so that the flag is reversible.
5. As a local-mode user, I want local delete and local inactive unchanged if they already differ from this bug.
6. As a portal user, I want the portal’s inactive flag left as it is, so that this desktop fix does not redefine it.

## Implementation Decisions

- The cloud listing command that today writes IsDeleted for Desativado writes the inactive flag instead.
- The “show disabled” filter reads the inactive flag, not IsDeleted.
- No data migration of rows already marked deleted by this bug. Existing rows stay as stored.

## Testing Decisions

- Desativar a cloud row clears it from the active list, leaves IsDeleted false, and shows it when inactive rows are requested.
- A row with IsDeleted true does not appear only because inactive rows were requested.
- Prior art: cloud listing save tests.

## Out of Scope

- Repairing rows already stored as deleted.
- Portal inactive behaviour.
- A new deleted-items screen.

## Further Notes

The visible word may still be the pre-AO90 spelling until the Avalonia copy spec. The flag change does not wait for that spelling.
