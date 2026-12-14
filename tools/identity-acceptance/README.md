# Windows Identity page acceptance

Use a disposable GAIA account on a loopback backend with Adaptive Identity and its reflection worker enabled. The account must have a named assistant, a linked reflection, an owner-corrected project entry with an accessible source message, and at least one profile tendency in the reset preview. Its journal needs enough entries for scrolling. The test opens production WinUI pages with local test credentials and in-memory settings in a separate build configuration. It does not save the editor drafts or confirm reset.

The test uses the production shell, including its navigation rail and content frame. It compares Identity and Assistants at wide and narrow widths and checks that opening a different top-level destination clears the previous return path.

On Windows with the desktop development prerequisites installed, run from the repository root:

```powershell
./tools/identity-acceptance/Run.ps1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/gaia-identity-capture -EntryId <corrected-entry-id>
```

The login file must contain `email` and `password`. Keep it outside source control. The default API is `http://127.0.0.1:3001/api/v1`; override it with `-Api` for a different local backend. The indicated directory receives rendered screenshots and a receipt. Each run replaces these evidence files. Inspect its contents before sharing screenshots because the journal and chat can include private text.

## Insights review

Use `-Insights -ReviewSetup` with a disposable owner with Insights off and no source grants.
The smoke opens setup, selects saved memory, verifies alert defaults and cancels the draft.
It checks the server revision to ensure no permission changed.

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

Use `-Insights -RoundTripReliability` separately against a disposable owner with an active
Personal commitment that has a confirmed deadline and supports protection. The owner needs
Learned memory, Tasks and Watchers, Commitments and Dependencies. Start with default priority
settings, personalization off and no alert channels enabled. This check opens the Windows
settings sections, cancels an automatic reminder grant, saves and verifies an alert policy,
then protects and unprotects the commitment, records feedback and acknowledges the alert.
It restores the original settings if their revision is still current. Item history remains
on the disposable owner.

Use `-Insights -RoundTripRanking` with two active Personal commitments and all delivery and
learning options off. This rates both commitments, applies, restores and dismisses the proposed
change in WinUI, checks the original permissions and restores the disposable owner’s preferences.

Use `-Insights -RoundTripTiming` with three active Personal commitments from saved memory.
Start with personalization, notifications, voice and scheduled briefings off. The test
snoozes three items, opens delivery settings, applies and restores a scoped briefing
preference, dismisses the suggestion and forgets the learned signals. It restores the
owner’s original preferences. The three items stay snoozed on the disposable owner.

Use `-Insights -RoundTripSituations` separately on an isolated owner with an active Personal goal
and a suggested or available insight. The smoke opens evidence, confirms a link, excludes and
restores it, and changes and restores the account investigation limit. It checks both desktop
and compact layouts. Link history remains on the disposable account.
Add `-RoundTripQuestions` with four additional active commitments, feedback learning off and
no existing feedback or notifications. This submits four conflicting ratings, explicitly
accepts, reverses and dismisses a clarification, then restores the account’s learning settings.

Run `-SyntheticInsightActivation` separately without a login to check foreground and background
delivery, stale notification rejection, a follow-up receipt and suggestion review. This captures
the native UI with a simulated transport. It does not register a real push endpoint.

```powershell
./tools/identity-acceptance/Run.ps1 -Insights -Api http://127.0.0.1:32571/api/v1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/insights-capture
```
