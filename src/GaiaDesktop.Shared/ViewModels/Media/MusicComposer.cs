using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Media;

namespace GaiaDesktop.Shared.ViewModels.Media;

public enum MusicTask { Create, Reference, Edit }

public sealed record MusicChoice(MusicTask Task, string Label)
{
    public override string ToString() => Label;
}

public sealed class MusicComposer : ObservableObject
{
    public const int PromptLimit = 8000;

    private MusicTask _task;
    private MusicModel _model;
    private MediaDto? _source;
    private string _format;
    private string _prompt = "";

    public MusicComposer(MusicModel model)
    {
        _model = model;
        _format = model.Capabilities.Formats[0];
    }

    public MusicModel Model
    {
        get => _model;
        set
        {
            if (!SetProperty(ref _model, value)) return;

            Task = MusicTask.Create;
            Source = null;
            Format = value.Capabilities.Formats[0];
            OnPropertyChanged(nameof(Choices));
            OnPropertyChanged(nameof(CanGenerate));
        }
    }

    public IReadOnlyList<MusicChoice> Choices
    {
        get
        {
            var choices = new List<MusicChoice> { new(MusicTask.Create, "New track") };
            if (Model.Capabilities.AudioReference)
                choices.Add(new(MusicTask.Reference, "Use an instrumental"));
            if (Model.Capabilities.Editing)
                choices.Add(new(MusicTask.Edit, "Edit a saved track"));

            return choices;
        }
    }

    public MusicTask Task
    {
        get => _task;
        set
        {
            if (!SetProperty(ref _task, value)) return;
            Source = null;
            OnPropertyChanged(nameof(CanGenerate));
        }
    }

    public string Format
    {
        get => _format;
        set
        {
            if (SetProperty(ref _format, value)) OnPropertyChanged(nameof(CanGenerate));
        }
    }

    public string Prompt
    {
        get => _prompt;
        set
        {
            if (SetProperty(ref _prompt, value)) OnPropertyChanged(nameof(CanGenerate));
        }
    }

    public MediaDto? Source
    {
        get => _source;
        set
        {
            if (SetProperty(ref _source, value)) OnPropertyChanged(nameof(CanGenerate));
        }
    }

    public bool CanUpload => Task == MusicTask.Reference &&
        Model.Capabilities is { AudioReference: true, MaxReferenceBytes: > 0, UploadPartBytes: > 0 };

    public bool CanGenerate => !string.IsNullOrWhiteSpace(Prompt) && Prompt.Length <= PromptLimit &&
        Model.Capabilities.Formats.Contains(Format) &&
        (Task == MusicTask.Create ? Source == null : Source != null && Accepts(Source));

    public bool Accepts(MediaDto item)
    {
        if (!item.IsAudio || string.IsNullOrWhiteSpace(item.Id) || item.Status is not ("" or "ready"))
            return false;

        var caps = Model.Capabilities;
        return Task switch
        {
            MusicTask.Edit => caps.Editing && item.IsEditableMusic && item.GenerationModel == Model.Id,
            MusicTask.Reference => caps.AudioReference && item.MimeType is "audio/wav" or "audio/mpeg"
                && item.FileSize <= caps.MaxReferenceBytes && ValidDuration(item.Duration),
            _ => false,
        };
    }

    // Duration metadata may be absent on imported audio. The server probes the file before generation.
    public bool ValidDuration(double? seconds) => seconds is not > 0 ||
        seconds >= Model.Capabilities.MinReferenceSeconds && seconds <= Model.Capabilities.MaxReferenceSeconds;

    public MusicGenerationRequest Build()
    {
        if (!CanGenerate) throw new InvalidOperationException("Check your prompt, format and selected audio.");

        return new MusicGenerationRequest(Model.Id, Prompt.Trim(), Format)
        {
            ReferenceMediaId = Task == MusicTask.Reference ? Source!.Id : null,
            EditMediaId = Task == MusicTask.Edit ? Source!.Id : null,
        };
    }
}
