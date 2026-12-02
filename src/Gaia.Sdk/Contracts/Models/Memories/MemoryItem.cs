namespace Gaia.Sdk.Contracts.Models.Memories;

public sealed class MemoryItem
{
    public string Id { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class MemoryPage
{
    public List<MemoryItem> Memories { get; set; } = new();
    public int Total { get; set; }
    public string? NextCursor { get; set; }
}

public sealed class UpdateMemoryRequest
{
    public string Memory { get; set; } = string.Empty;
}

public sealed class UpdateMemoryResponse
{
    public MemoryItem Memory { get; set; } = new();
}

public sealed class ClearMemoriesResult
{
    public int DeletedCount { get; set; }
}
