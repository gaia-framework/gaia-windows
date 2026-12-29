using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public enum DeskSection
{
    People,
    Mail,
    Files
}

public sealed record DeskGroup(string Heading, IReadOnlyList<DeskReview> Items);

public sealed partial class DeskViewModel
{
    public IReadOnlyList<DeskOperation> FileOperations { get; } = DeskOperation.All.Where(op => op.Section == DeskSection.Files).ToArray();

    public DeskOperation? ContactOperation { get; } = DeskOperation.Find("contact");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeopleSection), nameof(MailSection), nameof(FilesSection), nameof(EmptyHint))]
    private DeskSection section = DeskSection.Mail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private DeskGroup[] groups = [];

    public bool PeopleSection => Section == DeskSection.People;

    public bool MailSection => Section == DeskSection.Mail;

    public bool FilesSection => Section == DeskSection.Files;

    public string EmptyHint => Section switch
    {
        DeskSection.People => "Save a contact or look up someone in a connected address book.",
        DeskSection.Mail => "Email reviews and saved drafts will appear here.",
        _ => "Create a document or ask GAIA to prepare one."
    };

    partial void OnSectionChanged(DeskSection value) => RebuildGroups();

    partial void OnReviewsChanged(DeskReview[] value) => RebuildGroups();

    private void RebuildGroups()
    {
        var items = Reviews.Where(review => review.Section == Section).ToArray();
        var sections = new List<DeskGroup>();
        Add("Awaiting your review", items.Where(item => item.IsPending));
        Add("Check status", items.Where(item => item.Item.Status is "unknown" or "dispatching"));
        Add(Section switch
        {
            DeskSection.Mail => "Saved drafts",
            DeskSection.People => "Saved contacts",
            _ => "Your documents"
        }, items.Where(item => item.Saved));
        Add("Recent activity", items.Where(item => !item.Saved
            && item.Item.Status is not ("pending" or "unknown" or "dispatching")));
        Groups = sections.ToArray();

        void Add(string heading, IEnumerable<DeskReview> entries)
        {
            var rows = entries.ToArray();
            if (rows.Length != 0)
                sections.Add(new DeskGroup(heading, rows));
        }
    }

    public bool CanChangeMailAction => CanEdit && (Review?.Operation?.IsMail ?? false);

    public string AlternateMailAction => Review?.Item.Input.Kind == "send" ? "Save as draft…" : "Prepare to send…";

    [RelayCommand]
    public void ChangeMailAction()
    {
        if (!CanInteract || !CanChangeMailAction || Review == null)
            return;

        // Replace the pending revision. Only a completed draft can seed an independent send.
        var kind = Review.Item.Input.Kind == "send" ? "draft" : "send";
        Editor = new DeskEditor(DeskOperation.Find(kind)!, accounts, Reviews, Review.Item);
        Review = null;
        Message = "";
    }
}
