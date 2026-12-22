# Desk for contacts, email and files

Open **Desk** from Activity, **Open Desk** from Integrations, or **Desk** in the chat actions menu. In Voice chat select **Review in Desk**. Use the **People**, **Mail** and **Files** tabs to review your work. Each tab separates pending reviews and uncertain operations from saved items and recent activity. Desk requires a server that supports the authenticated integrations desk API.

## Ask GAIA about email

Choose **Mail → Ask GAIA** to open a new regular chat with an editable, unsent prompt. This chat uses your regular memory settings even if Fresh is your default. Your other chats, default setting and normal chat draft stay unchanged. No mailbox data is copied into the new chat. Use a regular chat or supported voice call with integrations enabled. Fresh chats and project-only conversations cannot prepare private Desk items.

To choose what GAIA can use, expand **Mail tools**. Start with identifying connected accounts, finding Desk items and preparing email. Select additional functions for organizing, summaries, attachments or follow-ups as needed. Only tools offered by the current server appear. The main switch applies to all tools selected in Settings for regular chats and calls. Choices save immediately and do not grant mailbox permissions. Start a new call after changing tools.

For example, ask “Draft a reply to Avery about Friday’s release and attach the report.” When GAIA prepares the message, choose **Review in Desk**. You can request changes in the same conversation before approving. The latest review replaces the earlier version, including on other devices. Check the exact account, recipients, body and file before confirming. No spoken response can approve sending.

Use **Edit** to fix a detail or choose **Save as draft** on a pending send to change the request. Select the destination, then choose **Prepare for review**. Only the new revision can be approved. **Prepare to send** on a pending draft works the same way. A previously saved draft stays available when preparing a separate send.

Chat and voice can also request a reply follow-up, an inbox briefing or cancellation. Review the exact request on screen before approving it. For cancellations, GAIA retrieves the matching record from your Insights schedules and displays its mailbox and timing. Check the expected recipient for a follow-up or the repeat days and unread count window for a briefing. If GAIA cannot verify the schedule or the displayed request conflicts with the approval, reject it and check **Follow-ups** or **Inbox briefings** in Desk.

For supported replies, summaries, mail actions and follow-ups, **Open in Gmail** or **Open in Outlook** opens the original message in the browser. The link is requested from the signed-in server when you choose it. If access has changed, the server does not support links or the message is no longer available, check the original in your mailbox.

## Choose an account

Keep an item private by selecting **Private · GAIA**. It belongs to your GAIA account and can appear on your other signed-in devices. For connected operations, open Integrations and enable the specific Google or Microsoft access you want. Save the selection, then reconnect if new consent is needed. A provider may grant broader OAuth access than the selected operation. The app lists an account for a connected action only when it has the relevant saved access and provider grants.

Private Desk items and voice review links open while connected accounts load. Account choices appear as each service responds. Mailbox schedules and edits to existing connected items wait for the account checks.

Press Alt to see access keys. Use F for **Find contacts**, Q for the search field, D for **Done** or B for **Back to Desk** when available. Enter in the search field starts a search. There is no default send action.

## Common tasks

- **New contact** saves a name with a phone number or email address. A primary address can have up to nine additional addresses, or two in Outlook. Nicknames, relationships and an optional date in YYYY-MM-DD format stay in GAIA. You can edit a private GAIA contact or a supported Google contact here. Edit existing Microsoft contacts in Outlook.
- **Link a nickname** on a new private contact lets you choose one address from a connected address book. The connected contact stays unchanged. GAIA checks the linked address before use.
- **Find contacts** searches private contacts or a connected address book. Each usable address has a separate result. Select an address to begin a private draft. Check the actual address before sending.
- Ask GAIA to prepare a draft. Confirm the review to keep it in GAIA or save a new draft in the selected mailbox. **Check mailbox draft** tells you whether a connected draft still matches the saved copy. If it changed or cannot be checked, review the draft in the mailbox first. **Create draft copy** and **Prepare to send** use the version shown in Desk and leave the original in place. Verify the sender, To, Cc, hidden recipients and any attached private GAIA document. Sending requires its own screen decision.
- Ask GAIA to summarize messages or organize mail. A partial result list means some matches have not been shown. Gmail supports applying and removing custom labels. Outlook supports moving messages to an eligible folder. Review each item before approving a change. An outcome can be different for each message.
- **New document** creates plain text, Markdown, Word or a supported Google Doc. On a completed private document, use **Revise a copy** for changes or **Save to cloud** for an unchanged copy. Each creates a new review. **Attach to a draft** adds the private document and any suggested email from chat or voice. Choose recipients yourself. The cloud copy excludes the email suggestion.
- **Edit Google Doc** supports simple documents with one tab. Enter the full text as you want it to read. Review the original and the changed range before saving. Formatting within that range may change. Use Google Docs for complex documents.
- **Compare files** compares two private GAIA documents or two supported Google Docs as text. You can copy supported private files within Google Drive or OneDrive. Rename and move are available in OneDrive. Choose a private folder in the same drive for a copy or move.

## Inbox briefings

For a private daily count, enable personal Insights, follow-ups and mailbox access. In Desk choose **Inbox briefings**, select a mailbox and review the time in your Insights time zone. Choose the previous 12 or 24 hours and whether to skip weekends. **Schedule briefing** starts one schedule for this mailbox. Return here for the latest count and check time. A partial result shows a lower bound. A missing count means the check was unavailable or has yet to run.

Each scheduled check counts up to 100 unread messages in your Inbox. It never saves message text, marks messages as read, sends a notification or takes action. **Remove briefing** stops checks and clears that count. To change the time, remove the old schedule and create another.

## Mail follow-ups

Enable personal Insights, follow-ups and a connected mailbox. In Desk open **Mail → Follow-ups**, choose that account and select **Find recent sent messages**. Pick a single-recipient sent item and check the expected address and deadline in your Insights time zone. **Follow this thread** authorizes checks for that thread only. GAIA cannot send a reply from this screen.

A reply that matches the expected sender and original message ends the watch. An ambiguous change stops tracking for you to check. Provider errors appear as unavailable. The absence of a visible reply in this thread says nothing about other channels. Remove a follow-up at any time. Checks expire seven days after the selected deadline.

## Review and recover

Private content is displayed as plain text. The client only follows a structured Desk item reference from the specific preparation tool. A link, email, transcript or spoken acknowledgment cannot confirm an operation. The current account must retrieve the review again before approval.

Pending items can be edited or cancelled. Edits require a new preview. Return to Desk on another device to open the latest revision. If it changed while you were reviewing it, the previous decision stops. Changes typed into an editor remain in memory until you prepare them.

Choosing a reply thread replaces the recipient list with the original sender and clears Cc and Bcc. If you already selected a contact with the sender’s address, Desk keeps its verification, including in a draft copy. Removing a reply source or changing its mailbox clears all recipients. Keep the original subject and sender. Threaded Outlook replies allow an attachment but only the original recipient. Check the body and any attachment before preparing the new review.

Moving a selected contact between To, Cc and Bcc keeps the contact and its version linked to that address. Selecting the same address again refreshes the contact in its current field. A Bcc recipient remains hidden from the other recipients. Switching sending accounts removes connected contacts from all three fields.

Desk compares the attachment name, size and SHA-256 fingerprint with the private document before confirming an email. It also verifies the downloaded bytes before showing a file picker. If either check fails, reopen the document and prepare a fresh review.

When creating a OneDrive file or folder, leave the destination blank to use GAIA’s app folder with creation access. If your account has read and write access without creation access, select an existing private folder. Search with a blank query to browse the root or enter an exact path such as `/Documents/Report.docx`.

If the result says **Checking progress** or **Outcome unknown**, check the original review and the provider. Avoid repeating the action. A provider may have accepted a request even if GAIA did not receive its reply.
