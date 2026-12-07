# Dia fechado — BackOffice still opens

Status: ready-for-agent

Covers U-29.

## Problem Statement

With the day closed, the POS swallows the click on BackOffice. The operator cannot leave the front for the back office until the day is open.

## Solution

Choosing BackOffice navigates there whether the day is open or closed. The closed-day guard still blocks a new sale. It does not block BackOffice.

## User Stories

1. As an operator with the day closed, I want BackOffice to open, so that I can look up documents without opening the day.
2. As an operator with the day open, I want BackOffice to open as it does today.
3. As an operator with the day closed, I want a new sale to stay blocked, so that closing the day still means no new tickets.
4. As an operator, I want the closed-day message when I try to sell, so that the reason is still explained.
5. As an operator who then opens the day, I want sales to work again.

## Implementation Decisions

- The closed-day interceptor excludes the BackOffice navigation. It does not gain a new session or a new route.
- Sale, payment, and table actions stay behind the closed-day guard.

## Testing Decisions

- With the day closed, the BackOffice command runs. A command that starts a sale does not.
- With the day open, both still run.
- Prior art: POS navigation and work-session tests.

## Out of Scope

- Changing how a day is opened or closed.
- The portal menu.

## Further Notes

None.
