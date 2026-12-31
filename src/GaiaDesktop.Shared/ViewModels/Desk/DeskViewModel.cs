using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations;
using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Tools;
using System.Net;
using System.Security.Cryptography;

namespace GaiaDesktop.Shared.ViewModels.Desk;

/// <summary>A Desk visit is scoped to one user and server. Private content never enters a chat transcript.</summary>
public sealed partial class DeskViewModel(
    DeskClient client,
    IIntegrationsClient integrations,
    IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens,
    IFileService files,
    Gaia.Sdk.Insights.InsightsClient insights,
    TimeProvider? clock = null,
    IUserSettingsService? settings = null,
    IToolService? catalog = null) : ObservableObject, IDisposable
{
    private readonly IGaiaAuthorizationNotifications? authority = tokens as IGaiaAuthorizationNotifications;
    private readonly long? generation = (tokens as IGaiaAuthorizationNotifications)?.AuthorizationGeneration;
    private readonly string server = endpoint.ApiBaseUrl;
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly CancellationTokenSource lifetime = new();
    private DeskAccount[] accounts = [];
    private DeskEntry[] people = [];
    private bool disposed;
    private int loadGeneration;
    private DeskMailTools? mailTools;

    public DeskMailTools? MailTools => settings == null || catalog == null
        ? null : mailTools ??= new DeskMailTools(catalog, settings, () => Current);

    public bool HasToolSettings => MailTools != null;

    public bool Current => !disposed && server == endpoint.ApiBaseUrl && generation == authority?.AuthorizationGeneration;

    public bool CanInteract => Current && !Busy;

    public bool Home => Editor == null && Review == null && !Choosing && !Following && !BriefingsOpen;

    public bool Editing => Editor != null && !Choosing;

    public bool Reviewing => Review != null;

    public bool Empty => Ready && Groups.Length == 0;

    public bool CanOpenMail => Ready && !CheckingAccounts;

    private bool OriginalAvailable => !CheckingAccounts || Review?.Item.Input.Provider == "local";

    public bool CanUseDraft => (Review?.IsDraft ?? false) && OriginalAvailable;

    public bool CanEdit => OriginalAvailable && Review is { IsPending: true, Operation: not null } currentReview
        && !currentReview.Item.Input.HasUnrecognizedFields()
        && CanCancel;

    public bool CanApprove => CanCancel && Review?.ApprovalError(time.GetUtcNow()) == null;

    public bool CanCancel => (Review?.CanDecide(time.GetUtcNow()) ?? false) && !DecisionBlocked;

    private static readonly string[] Providers = ["google", "microsoft"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(CancelCommand))]
    private bool busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty), nameof(CanOpenMail))]
    private bool ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenMail), nameof(CanEdit), nameof(CanUseDraft), nameof(CanChangeMailAction))]
    [NotifyPropertyChangedFor(nameof(OriginalMessages), nameof(MailboxLabel))]
    private bool checkingAccounts;

    [ObservableProperty]
    private DeskReview[] reviews = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Home), nameof(Editing))]
    private DeskEditor? editor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Home), nameof(Reviewing), nameof(CanUseDraft), nameof(CanEdit), nameof(CanApprove), nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CanChangeMailAction), nameof(AlternateMailAction))]
    [NotifyPropertyChangedFor(nameof(OriginalMessages), nameof(MailboxLabel))]
    [NotifyPropertyChangedFor(nameof(ApproveCommand), nameof(CancelCommand))]
    private DeskReview? review;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanApprove), nameof(CanCancel), nameof(CanChangeMailAction))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(CancelCommand))]
    private bool decisionBlocked;

    [ObservableProperty]
    private string message = string.Empty;

    [ObservableProperty]
    private string availability = string.Empty;

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task RefreshAsync() => InitializeAsync(null);

    public async Task InitializeAsync(string? reviewId)
    {
        if (!CanInteract)
            return;

        var generationAtStart = ++loadGeneration;
        await RunAsync(LoadOverviewAsync);

        if (!Current || !Ready || generationAtStart != loadGeneration)
            return;

        if (reviewId != null)
            await OpenAsync(reviewId);

        if (!Current || generationAtStart != loadGeneration)
            return;

        var token = lifetime.Token;

        try
        {
            await LoadConnectedAccountsAsync(generationAtStart, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing the dialog also stops the asynchronous account results stream.
        }
    }

    private async Task LoadConnectedAccountsAsync(int generationAtStart, CancellationToken token)
    {
        var unavailable = new List<string>();
        var pending = Providers.Select(provider => LoadAccountsAsync(provider, token));

        await foreach (var completed in Task.WhenEach(pending).WithCancellation(token))
        {
            var result = await completed;
            if (!Current || generationAtStart != loadGeneration)
                return;

            if (result.Unavailable != null)
                unavailable.Add(result.Unavailable);

            accounts = [.. accounts, .. result.Enabled];
            Editor?.AddAccounts(result.Enabled);
            AddPeopleSources(result.Enabled);
        }

        CheckingAccounts = false;
        Availability = unavailable.Count == 0 ? "" : $"Couldn't check {string.Join(" or ", unavailable)}. Check access in Integrations.";
    }

    private async Task LoadOverviewAsync(CancellationToken token)
    {
        Ready = false;
        CheckingAccounts = false;
        Availability = "";
        Editor = null;
        Review = null;
        CloseSearch();
        ResetMail();
        Reviews = [];
        accounts = [];
        people = [];

        var overview = await client.GetOverviewAsync(token);
        EnsureCurrent(token);

        accounts = [DeskAccount.Private];
        people = overview.Contacts;
        Reviews = overview.Items.OrderByDescending(item => item.Status == "pending")
            .ThenByDescending(item => item.CreatedAt).Select(item => new DeskReview(item)).ToArray();
        CheckingAccounts = true;
        Availability = "Checking connected accounts. Private items are available.";
        Ready = true;
    }

    private async Task<(DeskAccount[] Enabled, string? Unavailable)> LoadAccountsAsync(string provider, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            EnsureCurrent(token);
            var result = await integrations.GetProviderAccountsAsync(provider, timeout.Token);
            var enabled = result.Accounts.Where(account => !account.ReconnectRequired && !account.RevocationPending
                    && !string.IsNullOrWhiteSpace(account.ProviderAccountId))
                .Select(account => DeskAccount.From(provider, account)).ToArray();
            return (enabled, null);
        }
        catch (Exception)
        {
            // Provider failures are isolated. The caller discards results after teardown or a newer visit.
            return ([], provider == "google" ? "Google" : "Microsoft");
        }
    }

    [RelayCommand]
    public Task OpenAsync(string id) => RunAsync(async token =>
    {
        // A failed status check must leave the previous preview visible but non-actionable.
        if (Review?.IsPending ?? false)
            DecisionBlocked = true;

        var item = await client.GetItemAsync(id, token);
        EnsureCurrent(token);

        if (item.Id != id)
            throw new InvalidDataException();

        ShowReview(item);
    });

    [RelayCommand]
    public void Create(DeskOperation operation)
    {
        if (!CanInteract || !Ready)
            return;

        Message = "";
        Review = null;
        Editor = new DeskEditor(operation, accounts, Reviews);
    }

    [RelayCommand]
    public void Edit()
    {
        if (!CanInteract || !CanEdit || Review?.Operation == null)
            return;

        Editor = new DeskEditor(Review.Operation, accounts, Reviews, Review.Item);
        Review = null;
        Message = "";
    }

    [RelayCommand]
    public void UseDraft()
    {
        if (!CanInteract || !CanUseDraft || Review == null)
            return;

        Editor = new DeskEditor(DeskOperation.Find("send")!, accounts, Reviews, Review.Item, asSend: true);
        Review = null;
        Message = "Check the sending account, addresses and attachment. The saved draft will remain.";
    }

    [RelayCommand]
    public Task PrepareAsync() => RunAsync(async token =>
    {
        if (Editor == null)
            return;

        var input = Editor.Build();
        var error = Editor.PreparationError(input);

        if (error != null)
        {
            Message = error;
            return;
        }

        var item = await client.PrepareAsync(input, token);
        EnsureCurrent(token);
        ShowReview(item);
    });

    private IAsyncRelayCommand? approveCommand;
    private IAsyncRelayCommand? cancelCommand;

    public IAsyncRelayCommand ApproveCommand => approveCommand ??= DecisionCommand(Review, approve: true);

    public IAsyncRelayCommand CancelCommand => cancelCommand ??= DecisionCommand(Review, approve: false);

    partial void OnReviewChanged(DeskReview? value)
    {
        approveCommand = null;
        cancelCommand = null;
    }

    // A queued click on a stale draft must not authorize the send that replaced it.
    private AsyncRelayCommand DecisionCommand(DeskReview? displayed, bool approve)
    {
        bool MatchesReview() => displayed != null && displayed == Review && CanInteract && (approve ? CanApprove : CanCancel);

        return new AsyncRelayCommand(() => MatchesReview() ? DecideAsync(approve) : Task.CompletedTask, MatchesReview);
    }

    public Task ApproveAsync() => DecideAsync(true);

    public Task CancelAsync() => DecideAsync(false);

    private Task DecideAsync(bool approve) => RunAsync(token => SubmitDecisionAsync(approve, token), uncertain: true);

    private async Task<bool> CanSubmitDocumentAsync(DeskItem item, DeskReview displayed, CancellationToken token)
    {
        var copyId = item.Input.Provider == "local" ? null : item.Input.SourceDocumentId;
        if ((item.Input.AttachmentId ?? copyId) is { } id)
        {
            var file = new DeskReview(await client.GetItemAsync(id, token));
            EnsureCurrent(token);

            if (file.Item.Id != id || !file.CanExport || file.Document != displayed.Document
                || copyId != null && !file.MatchesCopy(item.Input)
                || !displayed.CanDecide(time.GetUtcNow()))
            {
                Message = copyId == null
                    ? "The attachment or review changed. Check its status before trying again."
                    : "The original document or review changed. Check its status before trying again.";
                return false;
            }
        }

        return true;
    }

    private async Task SubmitDecisionAsync(bool approve, CancellationToken token)
    {
        var displayed = Review;

        if (displayed == null || !(approve ? CanApprove : CanCancel))
        {
            DecisionBlocked = true;
            Message = "This preview is no longer current. Open it again.";
            return;
        }

        // A timeout is ambiguous. Keep buttons locked until the canonical item is fetched again.
        DecisionBlocked = true;
        var item = await client.GetItemAsync(displayed.Item.Id, token);
        EnsureCurrent(token);

        if (item.Id != displayed.Item.Id)
            throw new InvalidDataException();

        if (!displayed.Matches(item) || !displayed.CanDecide(time.GetUtcNow()))
        {
            ShowReview(item);
            Message = "This item changed or expired. Nothing was submitted. Review the latest version.";
            return;
        }

        if (approve && !await CanSubmitDocumentAsync(item, displayed, token))
            return;

        var receipt = await client.DecideAsync(item.Id, item.Revision, item.Digest, approve ? "approve" : "cancel", token);
        EnsureCurrent(token);

        if (receipt.Id != item.Id || receipt.Status == "pending")
            throw new InvalidDataException();

        ShowReview(receipt);
    }

    [RelayCommand]
    public Task ExportAsync() => RunAsync(async token =>
    {
        if (!(Review?.CanExport ?? false))
            return;

        var currentReview = Review;
        var item = currentReview.Item;
        var downloaded = await client.DownloadAsync(item.Id, token);

        try
        {
            EnsureCurrent(token);
            if (!(currentReview.Document?.Matches(downloaded.Bytes) ?? false))
            {
                Message = "The download does not match the reviewed document. No file was saved.";
                return;
            }

            var extension = item.Input.Format switch
            {
                "docx" => ".docx",
                "markdown" => ".md",
                _ => ".txt"
            };

            var name = Path.GetFileNameWithoutExtension(downloaded.FileName) + extension;
            var saved = false;
            await files.SaveStreamToFileAsync(name, extension, async (stream, cancellation) =>
            {
                EnsureCurrent(token);
                await stream.WriteAsync(downloaded.Bytes, cancellation);
                saved = true;
            }, token);

            if (Current)
                Message = saved ? "Saved a copy on this PC." : "Download cancelled.";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(downloaded.Bytes);
        }
    });

    private void ShowReview(DeskItem item)
    {
        Editor = null;
        DecisionBlocked = false;
        Review = new DeskReview(item);
        Section = Review.Section;
        Reviews = [Review, .. Reviews.Where(other => other.Item.Id != item.Id)];
        Message = Review.IsPending ? Review.ApprovalError(time.GetUtcNow()) ?? "" : "";
    }

    public void CheckReviewExpiry()
    {
        if (!CanInteract || DecisionBlocked || Review is not { IsPending: true } currentReview
            || currentReview.Item.ExpiresAt > time.GetUtcNow())
            return;

        DecisionBlocked = true;
        Message = "This review expired. Ask GAIA to prepare a new review.";
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, bool uncertain = false)
    {
        if (!CanInteract)
            return;

        Busy = true;
        Message = "";

        try
        {
            await action(lifetime.Token);
        }
        catch (Exception ex)
        {
            if (!Current)
                return;

            var status = ex switch
            {
                GaiaApiException api => api.StatusCode,
                HttpRequestException transport => transport.StatusCode,
                _ => null
            };

            Message = ProviderIssue(ex) ?? status switch
            {
                HttpStatusCode.Forbidden when Following || BriefingsOpen
                    => "Enable this mailbox and follow-ups in Insights, then refresh.",
                HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized
                    => "Access unavailable. Check Integrations or sign in again.",
                HttpStatusCode.Conflict when BriefingsOpen
                    => "Refresh to check for an existing briefing for this mailbox.",
                HttpStatusCode.UnprocessableEntity when BriefingsOpen
                    => "You can schedule up to five mailboxes. Remove a briefing first.",
                HttpStatusCode.Conflict when Following
                    => "The thread changed or is already followed. Refresh to check the latest status.",
                HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed
                    => "This item changed. Check your edits before opening the latest version.",
                HttpStatusCode.NotFound
                    => "Desk or this item is unavailable on the current server.",
                HttpStatusCode.TooManyRequests => "Too many requests. Wait a moment and check the latest status.",
                HttpStatusCode.UnprocessableEntity when Following
                    => "Choose the latest single-recipient sent message. Up to five threads can be followed at once.",
                HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest
                    => "Check that the account, message, recipients and destination support this action.",
                _ when uncertain => "The decision could not be confirmed. Check its status before trying again.",
                _ => "Desk couldn't complete this request. Check your connection, account access and selections."
            };
        }
        finally
        {
            Busy = false;
        }
    }

    private static string? ProviderIssue(Exception error) => (error as GaiaApiException)?.Code switch
    {
        "desk_google_people_disabled" => "Ask your administrator to enable the Google People API for this integration.",
        "desk_google_docs_disabled" => "Ask your administrator to enable the Google Docs API for this integration.",
        "desk_onedrive_license_required" => "OneDrive is unavailable for this account. Choose an account with OneDrive access.",
        "desk_onedrive_private_folder_required" => "Choose a private folder in OneDrive. Shared destinations are excluded.",
        _ => null
    };

    private void EnsureCurrent(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (!Current)
            throw new OperationCanceledException(token);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        Ready = false;
        CheckingAccounts = false;
        accounts = [];
        people = [];
        ResetMail();
        Reviews = [];
        Review = null;
        Editor = null;
        CloseSearch();
    }
}
