# Changelog

## 1.1.0 - 2026-12-04

### Windows app

- Paint the area to edit on a saved image, choose a compatible image editor, and review the selection in chat.

### .NET SDK

- Discover mask-capable image editors, upload a painted mask, and attach the selection to a chat Run.
- Ordinary chat Run requests now omit the legacy subagent capability header. GAIA uses the saved conversation or assistant setting to determine whether the Run can delegate.

## 1.0.0 - 2026-12-02

### .NET SDK

- Gaia.Sdk 1.0.1 uses GAIA Framework for the package author and MIT copyright notice.

### Windows app

- Assistant replies render headings, lists, tables and syntax-highlighted code. Copy individual code blocks using the keyboard or pointer.
- Chat bubbles size to their content while scrolling long replies. Tool approval badges stay centered when a summary wraps.
