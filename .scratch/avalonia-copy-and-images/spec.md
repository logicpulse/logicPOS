# Avalonia — remaining pre-AO90 literals and repeated images

Status: ready-for-agent

Covers the Avalonia half of U-53 and U-21. Portal strings and the portal mouse-move chatter are in the portal specs.

## Problem Statement

Avalonia still has hard-coded pre-AO90 spellings, including Desactivado mixed with Desativados on the cloud listing and the entity listing. Catalogue images can be requested once per row with no reuse.

## Solution

User-visible Avalonia strings use Portuguese (Portugal) from the existing resources. A listing reuses an image it already loaded for that article.

## User Stories

1. As a desktop user, I want Desativado rather than Desactivado on the cloud listing and the entity listing.
2. As a desktop user, I want the other hard-coded pre-AO90 words on those screens updated the same way.
3. As a desktop user, I want words that already come from resources to stay as they are when they are already AO90.
4. As a desktop user scrolling a catalogue, I want each article image loaded once per page, so that a long list does not request it per row.
5. As a desktop user, I want a missing image to stay the placeholder, so that caching does not invent a picture.

## Implementation Decisions

- Replace hard-coded user-visible strings with the existing resources. Do not add a new resource set for one word if the key exists.
- Image reuse is per article on the open listing. Leaving the listing may drop the cache. Do not change the image bytes or the storage format.

## Testing Decisions

- Assert the visible disabled label and that two rows of the same article do not each force a new image read.
- Prior art: listing tests and any image-load fake already used by the catalogue.

## Out of Scope

- Portal copy, portal mouse-move handlers, and the cloud IsDeleted flag (separate spec).
- XML comments, slnx folders, and Git history.

## Further Notes

The disabled-flag spec can ship before this spelling change.
