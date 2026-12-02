namespace Gaia.Sdk.Computers;

public sealed record ComputerResources(long WorkspaceCpuMillis, long WorkspaceMemoryBytes, int? WorkspaceStorageGiB,
    string? VmSize, ComputerHardware? Hardware, ComputerDisk? DataDisk);
public sealed record ComputerHardware(int Vcpus, double MemoryGiB);
public sealed record ComputerDisk(int SizeGiB, string Sku);
public sealed record ComputerPlacement(string ProfileId, string ProfileRevision, string Provider);
public sealed record HostedComputer(string Provider, string Location);
public sealed record Computer(string Id, string UserId, string Name, string Status, ComputerPlacement Placement,
    int Revision, ComputerResources? Resources, HostedComputer? Hosted, string? DefaultProfileId,
    string? HostedCapacityLimit, string? ExecutionAvailability)
{
    public DateTimeOffset? CreatedAt { get; init; }
    public long? AssignmentGeneration { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }

    public string? ExecutionUnavailableReason { get; init; }

    public string DisplayState => (Status, ExecutionUnavailableReason, ExecutionAvailability) switch
    {
        (_, "revoked", _) => "revoked",
        ("ready", "offline", _) => "offline",
        ("ready", _, "recovery_required") => "recovery_required",
        _ => Status,
    };

    public bool CanSelect => DisplayState == "ready" || (Hosted is not null && DisplayState is "stopped" or "starting");
}

public sealed record ComputerOffer(string Id, string Name, string Location, string? CostEstimate, ComputerResources? Resources)
{
    public bool Primary { get; init; }
}
public sealed record PersonalComputerProfile(string Id, string Location);
public sealed record ComputerPreference(string? ComputerId, string? ConversationId);
public sealed record ComputerPool(string Id, ComputerResources Resources);
public sealed record ComputerInventory(IReadOnlyList<Computer> Computers, string? NextCursor, string? DefaultComputerId,
    string? ConversationComputerId, IReadOnlyList<ComputerOffer>? PersonalProfiles, IReadOnlyList<ComputerPool>? WorkspacePools,
    IReadOnlyList<string>? ExecutionProfiles = null)
{
    public PersonalComputerProfile? PersonalProfile { get; init; }
}
public sealed record ComputerWorkspace(string Id, string? ConversationId, string Status, bool? Durable, bool? Gui,
    bool? StorageProvisioned, DateTimeOffset CreatedAt, string? RecoveryReason, DateTimeOffset? WaitingForCapacitySince)
{
    public string? ComputerId { get; init; }
    public ComputerPlacement? Placement { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}
public sealed record ComputerWorkspacePage(IReadOnlyList<ComputerWorkspace> Workspaces, string? NextCursor);
