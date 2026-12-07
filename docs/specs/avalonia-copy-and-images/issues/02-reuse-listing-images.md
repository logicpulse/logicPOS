# 02: A desktop listing loads each article image once

**What to build:** While a catalogue listing is open, each article image is loaded once and reused for every row of that article. A missing image stays the placeholder.

**Blocked by:** None (can start immediately).

**Status:** ready-for-agent

- [ ] Two visible rows of the same article do not each request the image.
- [ ] A different article can still load its own image.
- [ ] A missing image shows the placeholder.
