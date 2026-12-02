using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Mappers.ViewModels;
using GaiaDesktop.Shared.ViewModels;
using Newtonsoft.Json;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class VoiceMessageHistoryTests
{
    private const string Stored = """
        {"id":"message","role":"assistant","conversationId":"conversation","content":[],
         "voice":{"sessionId":"session","kind":"task_result","taskId":"task","contextRevision":9},
         "realtime":{"source":{"sessionId":"session","entryId":"entry"}}}
        """;

    [Fact]
    public void BothJsonCodecsAndModelMappingKeepDurableVoiceProvenance()
    {
        var legacy = JsonConvert.DeserializeObject<ChatMessageDto>(Stored)!;
        var sdk = System.Text.Json.JsonSerializer.Deserialize<ChatMessageDto>(Stored, JsonSerializerOptions.Web)!;

        foreach (var value in new[]
        {
            legacy,
            sdk
        }

        )
        {
            var restored = ChatMessageDto.FromChatMessage(value.ToChatMessage());

            Assert.Equal("task_result", restored.Voice?.Kind);
            Assert.Equal("task", restored.Voice?.TaskId);
            Assert.Equal(9, restored.Voice?.ContextRevision);
            Assert.Equal("entry", restored.Realtime?.Source?.EntryId);

            var model = new ChatMessageViewModel(restored);

            Assert.True(model.IsVoiceTaskResult);
            Assert.True(model.HasVoiceSession);

            var mapped = new ChatMessageViewModelMapper().MapToDto(model);

            Assert.Equal("session", mapped.Voice?.SessionId);
            Assert.Equal("entry", mapped.Realtime?.Source?.EntryId);
        }
    }

    [Fact]
    public async Task PersistedUpdatesEnableSessionReviewWithoutInventingSpeech()
    {
        var model = new ChatMessageViewModel(new ChatMessageDto { Id = "message" });
        var opened = "";
        model.ConfigureVoiceHistory(message =>
        {
            opened = message.Voice!.SessionId;

            return Task.CompletedTask;
        });

        Assert.False(model.VoiceHistoryCommand.CanExecute(null));
        new ChatMessageViewModelMapper().UpdateViewModelFromDto(JsonConvert.DeserializeObject<ChatMessageDto>(Stored)!, model);

        Assert.True(model.VoiceHistoryCommand.CanExecute(null));
        await model.VoiceHistoryCommand.ExecuteAsync(null);

        Assert.Equal("session", opened);
        Assert.True(model.IsVoiceTaskResult);
        Assert.Empty(model.Content);
        // A later content-only update must not erase durable provenance.
        model.UpdateFromDto(new ChatMessageDto { Id = "message", Role = "assistant" });

        Assert.True(model.IsVoiceTaskResult);
    }
}
