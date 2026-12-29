# 0057 - ClosedXML writes the organizer's entries file

**Status:** Accepted
**Date:** 2026-12-29

## Context

The organizer downloads every entry as an `.xlsx` file, to label bottles, check payments and contact brewers (FR-342). Dates and numbers must be typed, and no text written by a brewer may become a formula (FR-343). .NET cannot write the format. [ADR-0056](0056-registration-as-only-source-of-beers.md) removed ClosedXML together with the beer import, so nothing in the solution could.

## Decision

1. **ClosedXML 0.105.1 (MIT)**, the library used until that removal.
2. **Referenced directly by the Organization module**, in `Entries/Shared/RegistrationsWorkbook.cs`. It has one user, as QuestPDF has in Publication, so it gets no building block.
3. **Write only.** The application still reads no spreadsheets.
4. **Fixed column widths**, so the output does not depend on the fonts of the container.
5. **Created on request, never stored.**

## Consequences

- Typed cells come from the library: a string set as a value is never a formula.
- Two traps, both handled in `RegistrationsWorkbook`: ClosedXML drops a leading apostrophe (it is doubled), and dates before 1900 cannot be stored (written as text).
- The image grows a few MB with the transitive dependencies (OpenXML SDK, fonts), which the vulnerable-package check now covers.
- The workbook is built in memory, which suits hundreds of entries.
- The constitution's stack list does not name the library.

## Alternatives considered

- **CSV:** no dependency, but no types; spreadsheets guess dates and numbers, mangle accents depending on locale and evaluate text that starts like a formula unless it is altered.
- **A building block:** an abstraction with a single caller.
- **OpenXML SDK by hand:** one dependency fewer, but much code for cells, styles and shared strings.
