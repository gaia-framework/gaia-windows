# Desk for contacts, email and files

Open **Desk** from Activity, **Open Desk** from Integrations, or **Desk** in the chat actions menu. In Voice chat select **Review in Desk**. When a supported call or chat prepares an item, its typed result can open that same review. Desk requires a server that supports the authenticated integrations desk API.

## Choose an account

Keep an item private by selecting **Private · GAIA**. It belongs to your GAIA account and can appear on your other signed-in devices. For connected operations, open Integrations and enable the specific Google or Microsoft access you want. Save the selection, then reconnect if new consent is needed. A provider may grant broader OAuth access than the selected operation. The app lists an account for a connected action only when it has the relevant saved access and provider grants.

## Common tasks

- **Contact** saves a name with a phone number or email address. Nicknames stay in GAIA. Choose an existing contact first to update it. For contact edits that cannot be protected against a competing change, use the provider's editor.
- **Find contacts** searches private contacts or a connected address book. Select an email address to begin a private draft. Check the actual address before sending.
- **Email draft** prepares a draft. Confirm the review to keep it in GAIA or save a new draft in the selected mailbox. **Prepare to send** opens a separate editor and preserves the saved draft. Verify the sender, To, Cc, hidden recipients and any attached private GAIA document. Sending requires its own screen decision.
- **Summarize messages** and **Organize mail** operate on selected results. A partial result list means some matches have not been shown. For Gmail use **Apply label** or **Remove label** to update a custom label. For Outlook use **Move to folder** to choose an eligible folder. Review each item before approving a change. An outcome can be different for each message.
- **New document** creates plain text, Markdown, Word or a supported Google Doc. Save a private copy for an explicit PC download or an email attachment. For a connected file, inspect the account and folder before saving. **Edit Google Doc** replaces text and formatting in the first tab of a supported document. Use a new copy or the provider editor when preserving complex content matters.
- **Compare files** compares two private GAIA documents or two supported Google Docs as text. File operations vary by provider and access. Unsupported operations remain unavailable.

## Inbox briefings

For a private daily count, enable personal Insights, follow-ups and mailbox access. In Desk choose **Inbox briefings**, select a mailbox and review the time in your Insights time zone. Choose the previous 12 or 24 hours and whether to skip weekends. **Schedule briefing** starts one schedule for this mailbox. Return here for the latest count and check time. A partial result shows a lower bound. A missing count means the check was unavailable or has yet to run.

Each scheduled check counts up to 100 unread messages in your Inbox. It never saves message text, marks messages as read, sends a notification or takes action. **Remove briefing** stops checks and clears that count. To change the time, remove the old schedule and create another.

## Mail follow-ups

Enable personal Insights, follow-ups and a connected mailbox. In Desk open **Mail follow-ups**, choose that account and select **Find recent sent messages**. Pick a single-recipient sent item and check the expected address and deadline in your Insights time zone. **Follow this thread** authorizes checks for that thread only. GAIA cannot send a reply from this screen.

A reply that matches the expected sender and original message ends the watch. An ambiguous change stops tracking for you to check. Provider errors appear as unavailable. The absence of a visible reply in this thread says nothing about other channels. Remove a follow-up at any time. Checks expire seven days after the selected deadline.

## Review and recover

Private content is displayed as plain text. The client only follows a structured Desk item reference from the specific preparation tool. A link, email, transcript or spoken acknowledgment cannot confirm an operation. The current account must retrieve the review again before approval.

Pending items can be edited or cancelled. Edits require a new preview. Return to Desk on another device to open the latest revision. If it changed while you were reviewing it, the previous decision stops. Changes typed into an editor remain in memory until you prepare them.

Choosing a different reply thread replaces the recipient list and clears Cc and Bcc. Removing a reply source or changing its mailbox also clears those addresses. Check the body and any attachment before preparing the new review.

Desk compares the attachment name, size and SHA-256 fingerprint with the private document before confirming an email. It also verifies the downloaded bytes before showing a file picker. If either check fails, reopen the document and prepare a fresh review.

When creating a OneDrive file or folder, leave the destination blank to use GAIA’s app folder with creation access. If your account has read and write access without creation access, select an existing private folder.

If the result says **Checking progress** or **Outcome unknown**, check the original review and the provider. Avoid repeating the action. A provider may have accepted a request even if GAIA did not receive its reply.
