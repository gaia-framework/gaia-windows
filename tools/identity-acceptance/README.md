# Windows Identity page acceptance

Use a disposable GAIA account on a loopback backend with Adaptive Identity and its reflection worker enabled. The account must have a named assistant, a linked reflection, an owner-corrected project entry with an accessible source message, and at least one profile tendency in the reset preview. Its journal needs enough entries for scrolling. The test opens production WinUI pages with local test credentials and in-memory settings in a separate build configuration. It does not save the editor drafts or confirm reset.

The test uses the production shell, including its navigation rail and content frame. It compares Identity and Assistants at wide and narrow widths and checks that opening a different top-level destination clears the previous return path.

On Windows with the desktop development prerequisites installed, run from the repository root:

```powershell
./tools/identity-acceptance/Run.ps1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/gaia-identity-capture -EntryId <corrected-entry-id>
```

The login file must contain `email` and `password`. Keep it outside source control. The default API is `http://127.0.0.1:3001/api/v1`; override it with `-Api` for a different local backend. The indicated directory receives rendered screenshots and a receipt. Each run replaces these evidence files. Inspect its contents before sharing screenshots because the journal and chat can include private text.
