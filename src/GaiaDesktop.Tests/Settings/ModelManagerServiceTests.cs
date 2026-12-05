using GaiaDesktop.Services.Common;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Services.Models;

namespace GaiaDesktop.Tests;

public sealed class ModelManagerServiceTests
{
    [Fact]
    public async Task Refresh_PreservesCapabilitiesAndUsesUnknownAsUnsupported()
    {
        var service = new ModelManagerService(new FakeModelService(new ModelApiResponse
        {
            DefaultModel = "vision-model",
            Models =
            [
                new ModelInfo { Id = "vision-model", InputModalities = ["text", "image"] },
                new ModelInfo { Id = "video-model", InputModalities = ["text", "image", "video"] },
                new ModelInfo { Id = "text-model", InputModalities = ["text"] },
            ],
        }));

        await service.RefreshDynamicModelsAsync();

        Assert.Equal("vision-model", service.DefaultModel);
        Assert.True(service.SupportsInput("vision-model", "IMAGE"));
        Assert.False(service.SupportsInput("text-model", "image"));
        Assert.False(service.SupportsInput("missing-model", "image"));
        Assert.True(service.SupportsInput("video-model", "video"));
        Assert.False(service.SupportsInput("vision-model", "video"));
        Assert.False(service.SupportsInput("text-model", "video"));
        Assert.False(service.SupportsInput("missing-model", "video"));
    }

    private sealed class FakeModelService(ModelApiResponse response) : IModelService
    {
        public Task<ModelApiResponse> GetModelCatalogAsync() => Task.FromResult(response);
        public Task<List<ModelInfo>> GetModelsAsync() => Task.FromResult(response.Models);
        public Task<List<ModelInfo>> GetImageModelsAsync() =>
            Task.FromResult(response.Models.Where(model => model.InputModalities.Contains("image")).ToList());
    }
}
