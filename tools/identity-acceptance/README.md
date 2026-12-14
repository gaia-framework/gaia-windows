# Windows Identity page acceptance

Use a disposable GAIA account on a loopback backend with Adaptive Identity and its reflection worker enabled. The account must have a named assistant, a linked reflection, an owner-corrected project entry with an accessible source message, and at least one profile tendency in the reset preview. Its journal needs enough entries for scrolling. The test opens production WinUI pages with local test credentials and in-memory settings in a separate build configuration. It does not save the editor drafts or confirm reset.

The test uses the production shell, including its navigation rail and content frame. It compares Identity and Assistants at wide and narrow widths and checks that opening a different top-level destination clears the previous return path.

On Windows with the desktop development prerequisites installed, run from the repository root:

```powershell
./tools/identity-acceptance/Run.ps1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/gaia-identity-capture -EntryId <corrected-entry-id>
```

The login file must contain `email` and `password`. Keep it outside source control. The default API is `http://127.0.0.1:3001/api/v1`; override it with `-Api` for a different local backend. The indicated directory receives rendered screenshots and a receipt. Each run replaces these evidence files. Inspect its contents before sharing screenshots because the journal and chat can include private text.

## Insights review

Use `-Insights` to run the Insights checks instead of the Identity checks. The disposable account needs
Insights enabled, a personal update awaiting review and a server supporting review and quiet previews.
The login JSON can also contain a disposable `GAIA_INSIGHTS_FIXTURE_TOKEN` and its matching
`GAIA_INSIGHTS_FIXTURE_API` loopback URL. This mode exercises the native page in dark and light themes,
checks compact and desktop layouts, opens evidence and compares settings without saving them.
It checks whether the optional daily model limit matches the server. The default smoke also cancels
a discussion preview, opens and edits a separate draft, then cancels back to the authorized insight
without sending a message or creating a chat.
Add `-MarkReviewed` to advance the disposable account’s review checkpoint once and verify the live
session event, inbox and read state. Omit that switch when reusing the same unreviewed batch.
With Learned memory and Commitments already selected, add `-RoundTripDateQuestions` to save
the opposite date question preference, read it back, then restore and verify the original choice.
This optional check writes two revisions on the disposable account.

```powershell
./tools/identity-acceptance/Run.ps1 -Insights -Api http://127.0.0.1:32571/api/v1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/insights-capture
```
