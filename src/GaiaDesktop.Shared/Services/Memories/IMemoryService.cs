using Gaia.Sdk.Memories;

namespace GaiaDesktop.Shared.Services.Memories;

public interface IMemoryService : IMemoriesClient;

public sealed class DuplicateMemoryException : Exception
{
    public DuplicateMemoryException() : base("An identical memory already exists.") { }
}
