# 01: Desativado no longer writes logical delete

**What to build:** On the Avalonia cloud listing, marking a row disabled sets inactive and does not set deleted. Showing disabled rows lists inactive rows only. A deleted row is not listed there.

**Blocked by:** None (can start immediately).

**Status:** ready-for-agent

- [ ] Disabling a cloud row leaves logical delete unset and marks it inactive.
- [ ] The active list hides that row.
- [ ] Showing disabled rows includes it.
- [ ] A logically deleted row is not included only because disabled rows are shown.
- [ ] Enabling the row clears inactive and shows it on the active list again.
