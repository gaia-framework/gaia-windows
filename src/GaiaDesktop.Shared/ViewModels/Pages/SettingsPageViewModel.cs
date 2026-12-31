using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Dto.Users;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Models.Prompts;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Models.Notifications;
using GaiaDesktop.Shared.Models.Realtime;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.Services.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Prompts;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Integrations;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.Services.Speech;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using GaiaDesktop.Shared.Models.Session;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class ConnectedDeviceRuleActionParameterFormViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private string _value = string.Empty;

        public ConnectedDeviceRuleActionParameterFormViewModel(DeviceActionParameterDescriptor descriptor)
        {
            Descriptor = descriptor;
            Value = descriptor.Advanced == true
                ? string.Empty
                : ConvertParameterValueToString(descriptor.DefaultValue);
        }

        public DeviceActionParameterDescriptor Descriptor { get; }
        public string Name => Descriptor.Name;
        public string Label => Descriptor.Required == true ? $"{Descriptor.Label} *" : Descriptor.Label;
        public string Type => Descriptor.Type;
        public string? Description
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Descriptor.Description))
                {
                    if (Descriptor.Unit == null)
                        return null;

                    return $"Unit: {Descriptor.Unit}.";
                }

                return Descriptor.Description;
            }
        }
        public bool IsBoolean => string.Equals(Type, "boolean", StringComparison.OrdinalIgnoreCase);
        public bool IsEnum => string.Equals(Type, "enum", StringComparison.OrdinalIgnoreCase);
        public bool IsTextOrNumber => !IsBoolean && !IsEnum;
        public bool IsAdvanced => Descriptor.Advanced == true;
        public IEnumerable<string> OptionLabels => Descriptor.Options?.Select(option => option.Label) ?? Enumerable.Empty<string>();
        public string Value { get => _value; set => SetProperty(ref _value, value ?? string.Empty); }
        public bool BooleanValue
        {
            get => bool.TryParse(Value, out var value) && value;
            set => Value = value ? "true" : "false";
        }

        public object? ToPayloadValue()
        {
            var raw = Value.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                if (Descriptor.Required == true)
                {
                    throw new InvalidOperationException($"{Descriptor.Label} is required.");
                }

                return null;
            }

            if (IsBoolean)
            {
                return bool.TryParse(raw, out var boolValue) && boolValue;
            }

            if (string.Equals(Type, "number", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Type, "integer", StringComparison.OrdinalIgnoreCase))
            {
                return ParseNumber(raw);
            }

            if (IsEnum)
            {
                var option = Descriptor.Options?.FirstOrDefault(candidate => string.Equals(candidate.Label, raw, StringComparison.OrdinalIgnoreCase));
                if (option == null) throw new InvalidOperationException($"Choose an advertised value for {Descriptor.Label}.");
                return NormalizeJsonValue(option.Value);
            }

            return raw;
        }

        private object ParseNumber(string raw)
        {
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var numericValue) || !double.IsFinite(numericValue))
            {
                throw new InvalidOperationException($"{Descriptor.Label} needs a valid number.");
            }

            if (Descriptor.Min.HasValue && numericValue < Descriptor.Min.Value)
            {
                throw new InvalidOperationException($"{Descriptor.Label} must be at least {Descriptor.Min.Value}.");
            }

            if (Descriptor.Max.HasValue && numericValue > Descriptor.Max.Value)
            {
                throw new InvalidOperationException($"{Descriptor.Label} must be at most {Descriptor.Max.Value}.");
            }

            if (string.Equals(Type, "integer", StringComparison.OrdinalIgnoreCase))
            {
                if (!double.IsInteger(numericValue) || numericValue < int.MinValue || numericValue > int.MaxValue)
                    throw new InvalidOperationException($"{Descriptor.Label} needs a whole number.");
                return Convert.ToInt32(numericValue);
            }

            return numericValue;
        }

        public void LoadValue(JsonElement value)
        {
            var option = IsEnum ? Descriptor.Options?.FirstOrDefault(candidate =>
                JsonSerializer.Serialize(NormalizeJsonValue(candidate.Value)) == JsonSerializer.Serialize(NormalizeJsonValue(value))) : null;
            Value = option?.Label ?? ConvertParameterValueToString(value);
        }

        private static string ConvertParameterValueToString(object? value)
        {
            var normalized = NormalizeJsonValue(value);
            return Convert.ToString(normalized, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static object? NormalizeJsonValue(object? value)
        {
            if (value is JsonElement element)
            {
                return element.ValueKind switch
                {
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.Number when element.TryGetInt32(out var intValue) => intValue,
                    JsonValueKind.Number when element.TryGetDouble(out var doubleValue) => doubleValue,
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
            }

            return value;
        }
    }

    public sealed class ConnectedDeviceRuleEffectFormViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private const string EventDeviceTarget = "event_device";
        private const string InvokeDeviceActionEffect = "invoke_device_action";
        private const string NotifyEffect = "notify";
        private const string PostMessageEffect = "post_message";
        private const string RealtimeMediaEffect = "realtime_media";
        private const string RunAiEffect = "run_ai";
        private const string StartStreamOperation = "start_stream";
        private const string WritePermission = "write";

        private string _id = Guid.NewGuid().ToString("N");
        private string _type = NotifyEffect;
        private bool _enabled = true;
        private bool _required = true;
        private bool _delayEnabled;
        private int? _delaySeconds;
        private string _label = string.Empty;
        private string _title = string.Empty;
        private string _message = string.Empty;
        private string _instructions = string.Empty;
        private bool _includeEventMedia;
        private string _targetKind = EventDeviceTarget;
        private ConnectedDeviceViewModel? _targetDevice;
        private string _action = string.Empty;
        private ObservableCollection<ConnectedDeviceRuleActionParameterFormViewModel> _parameters = new();
        private string _originalAction = string.Empty;
        private JsonElement? _originalPayload;
        private bool _actionMetadataUnavailable;
        private string _requiredPermission = WritePermission;
        private int? _timeoutMs;
        private bool _notify = true;
        private string _operation = StartStreamOperation;
        private string _sourceId = string.Empty;
        private string _profileId = string.Empty;
        private int _maximumSeconds = 300;
        private string _prompt = string.Empty;
        private int _frameCount = 1;
        private bool _retainEvidence;
        private string _delivery = "notification_only";
        private static readonly string[] NotificationDeliveries = ["notification_only", "origin_conversation", "dedicated_conversation"];
        private static readonly string[] ConversationDeliveries = ["origin_conversation", "dedicated_conversation"];
        public IReadOnlyList<string> DeliveryOptions => Type == NotifyEffect ? NotificationDeliveries : ConversationDeliveries;
        public string Delivery { get => _delivery; set => SetProperty(ref _delivery, value); }
        public ConnectedDeviceEventRuleEffect? OriginalEffect { get; set; }
        public string? OriginalTargetDeviceId { get; set; }
        public string ParametersAction { get; set; } = string.Empty;
        public bool Notify { get => _notify; set => SetProperty(ref _notify, value); }
        public string Operation { get => _operation; set { if (SetProperty(ref _operation, value)) { OnPropertyChanged(nameof(IsCameraAnalysis)); OnPropertyChanged(nameof(PreviewText)); } } }
        public string SourceId { get => _sourceId; set { if (value != null && SetProperty(ref _sourceId, value)) ActionTargetChanged?.Invoke(this, EventArgs.Empty); } }
        public string ProfileId { get => _profileId; set { if (value != null) SetProperty(ref _profileId, value); } }
        public int MaximumSeconds { get => _maximumSeconds; set => SetProperty(ref _maximumSeconds, value); }
        public string Prompt { get => _prompt; set => SetProperty(ref _prompt, value ?? string.Empty); }
        public int FrameCount { get => _frameCount; set => SetProperty(ref _frameCount, value); }
        public bool RetainEvidence { get => _retainEvidence; set => SetProperty(ref _retainEvidence, value); }
        public ObservableCollection<string> CameraSourceIds { get; } = new();
        public ObservableCollection<string> CameraProfileIds { get; } = new();
        public IReadOnlyList<string> CameraOperations { get; } = new[] { StartStreamOperation, "start_recording", "analyze_stream" };

        public event EventHandler? ActionTargetChanged;

        public string Id { get => _id; set => SetProperty(ref _id, string.IsNullOrWhiteSpace(value) ? Guid.NewGuid().ToString("N") : value); }
        public string Type
        {
            get => _type;
            set
            {
                if (!SetProperty(ref _type, value ?? NotifyEffect))
                    return;

                if (value != NotifyEffect && Delivery == "notification_only")
                    Delivery = "dedicated_conversation";

                OnPropertyChanged(string.Empty);
                ActionTargetChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public bool Enabled { get => _enabled; set { if (SetProperty(ref _enabled, value)) { OnPropertyChanged(nameof(EnabledText)); } } }
        public bool Required { get => _required; set { if (SetProperty(ref _required, value)) { OnPropertyChanged(nameof(BehaviorText)); } } }
        public bool DelayEnabled { get => _delayEnabled; set { if (SetProperty(ref _delayEnabled, value)) { OnPropertyChanged(nameof(HasDelay)); OnPropertyChanged(nameof(DelayText)); } } }
        public int? DelaySeconds { get => _delaySeconds; set { if (SetProperty(ref _delaySeconds, value)) { OnPropertyChanged(nameof(DelayText)); } } }
        public string Label { get => _label; set { if (SetProperty(ref _label, value ?? string.Empty)) { OnPropertyChanged(nameof(DisplayText)); } } }
        public string Title { get => _title; set => SetProperty(ref _title, value ?? string.Empty); }
        public string Message { get => _message; set { if (SetProperty(ref _message, value ?? string.Empty)) { OnPropertyChanged(nameof(PreviewText)); } } }
        public string Instructions { get => _instructions; set => SetProperty(ref _instructions, value ?? string.Empty); }
        public bool IncludeEventMedia { get => _includeEventMedia; set => SetProperty(ref _includeEventMedia, value); }
        public string TargetKind { get => _targetKind; set { if (SetProperty(ref _targetKind, value ?? EventDeviceTarget)) { OnPropertyChanged(nameof(IsSpecificDeviceTarget)); OnPropertyChanged(nameof(PreviewText)); ActionTargetChanged?.Invoke(this, EventArgs.Empty); } } }
        public ConnectedDeviceViewModel? TargetDevice
        {
            get => _targetDevice;
            set
            {
                if (!SetProperty(ref _targetDevice, value))
                    return;

                if (value != null)
                    OriginalTargetDeviceId = value.Id;

                ActionTargetChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public string Action { get => _action; set { if (SetProperty(ref _action, value ?? string.Empty)) { OnPropertyChanged(nameof(DisplayText)); OnPropertyChanged(nameof(PreviewText)); ActionTargetChanged?.Invoke(this, EventArgs.Empty); } } }
        public ObservableCollection<ConnectedDeviceRuleActionParameterFormViewModel> Parameters { get => _parameters; set { if (SetProperty(ref _parameters, value ?? new ObservableCollection<ConnectedDeviceRuleActionParameterFormViewModel>())) { OnPropertyChanged(nameof(HasParameters)); OnPropertyChanged(nameof(HasAdvancedParameters)); OnPropertyChanged(nameof(NormalParameters)); OnPropertyChanged(nameof(AdvancedParameters)); } } }
        public string OriginalAction { get => _originalAction; set => SetProperty(ref _originalAction, value ?? string.Empty); }
        public JsonElement? OriginalPayload { get => _originalPayload; set => SetProperty(ref _originalPayload, value); }
        public bool ActionMetadataUnavailable { get => _actionMetadataUnavailable; set => SetProperty(ref _actionMetadataUnavailable, value); }
        public string RequiredPermission { get => _requiredPermission; set => SetProperty(ref _requiredPermission, value ?? WritePermission); }
        public int? TimeoutMs { get => _timeoutMs; set => SetProperty(ref _timeoutMs, value); }
        public bool IsRunAi => string.Equals(Type, RunAiEffect, StringComparison.OrdinalIgnoreCase);
        public bool IsDeviceAction => string.Equals(Type, InvokeDeviceActionEffect, StringComparison.OrdinalIgnoreCase);
        public bool IsCamera => Type == RealtimeMediaEffect;
        public bool IsCameraAnalysis => IsCamera && Operation == "analyze_stream";
        public bool IsMessageEffect => Type is NotifyEffect or PostMessageEffect or RunAiEffect;
        public bool CanIncludeEventMedia => IsRunAi || string.Equals(Type, PostMessageEffect, StringComparison.OrdinalIgnoreCase);
        public bool IsSpecificDeviceTarget => string.Equals(TargetKind, "device", StringComparison.OrdinalIgnoreCase);
        public bool HasDelay => DelayEnabled;
        public bool HasParameters => Parameters.Count > 0;
        public IEnumerable<ConnectedDeviceRuleActionParameterFormViewModel> NormalParameters => Parameters.Where(parameter => !parameter.IsAdvanced);
        public IEnumerable<ConnectedDeviceRuleActionParameterFormViewModel> AdvancedParameters => Parameters.Where(parameter => parameter.IsAdvanced);
        public bool HasAdvancedParameters => Parameters.Any(parameter => parameter.IsAdvanced);
        public string DisplayText => Type switch
        {
            RunAiEffect => "AI run",
            PostMessageEffect => "Message",
            RealtimeMediaEffect => "Camera",
            InvokeDeviceActionEffect => string.IsNullOrWhiteSpace(Action) ? "Device action" : $"Device action: {Action}",
            NotifyEffect => "Notification",
            _ => $"Unsupported effect: {Type}",
        };
        public string BehaviorText => Required ? "Stops on failure" : "Continues on failure";
        public string EnabledText => Enabled ? "Enabled" : "Disabled";
        public string DelayText => DelayEnabled && DelaySeconds is > 0 ? $"Delay {DelaySeconds}s" : "Immediate";
        public string PreviewText => Type switch
        {
            RunAiEffect => "Run GAIA in a dedicated conversation.",
            PostMessageEffect => "Post message to a dedicated conversation.",
            RealtimeMediaEffect => $"{Operation}: {SourceId} / {ProfileId}",
            InvokeDeviceActionEffect when string.IsNullOrWhiteSpace(Action) => "Choose a device action.",
            InvokeDeviceActionEffect => $"Run {Action} on {(IsSpecificDeviceTarget ? "selected device" : "event device")}.",
            _ => string.IsNullOrWhiteSpace(Message) ? "Notify when this event happens." : $"Notify: {Message}",
        };

        public static ConnectedDeviceRuleEffectFormViewModel FromModel(ConnectedDeviceEventRuleEffect effect, IEnumerable<ConnectedDeviceViewModel> devices)
        {
            return new ConnectedDeviceRuleEffectFormViewModel
            {
                Id = string.IsNullOrWhiteSpace(effect.Id) ? Guid.NewGuid().ToString("N") : effect.Id,
                Type = string.IsNullOrWhiteSpace(effect.Type) ? NotifyEffect : effect.Type,
                OriginalEffect = effect,
                Delivery = effect.Delivery,
                OriginalTargetDeviceId = effect.Target?.DeviceId,
                Notify = effect.Type == RunAiEffect ? effect.NotifyOnCompletion ?? true : effect.Notify ?? true,
                Operation = effect.Operation ?? StartStreamOperation,
                SourceId = effect.SourceId ?? string.Empty,
                ProfileId = effect.ProfileId ?? string.Empty,
                MaximumSeconds = effect.MaximumSeconds ?? 300,
                Prompt = effect.Prompt ?? string.Empty,
                FrameCount = effect.FrameCount ?? 1,
                RetainEvidence = effect.RetainEvidence ?? false,
                Enabled = effect.Enabled,
                Required = effect.Required,
                DelayEnabled = effect.DelaySeconds is > 0,
                DelaySeconds = effect.DelaySeconds is > 0 ? effect.DelaySeconds : null,
                Label = effect.Label ?? string.Empty,
                Title = effect.Title ?? string.Empty,
                Message = effect.Message ?? string.Empty,
                Instructions = effect.Instructions ?? string.Empty,
                IncludeEventMedia = effect.IncludeEventMedia == true,
                TargetKind = effect.Target?.Kind ?? EventDeviceTarget,
                TargetDevice = effect.Target?.Kind == "device"
                    ? devices.FirstOrDefault(device => device.Id == effect.Target.DeviceId)
                    : null,
                Action = effect.Action ?? string.Empty,
                OriginalAction = effect.Action ?? string.Empty,
                OriginalPayload = effect.Payload?.ValueKind is JsonValueKind.Undefined or null ? null : effect.Payload,
                RequiredPermission = string.IsNullOrWhiteSpace(effect.RequiredPermission) ? WritePermission : effect.RequiredPermission,
                TimeoutMs = effect.TimeoutMs,
            };
        }

        public ConnectedDeviceEventRuleEffect BuildEffect(IEnumerable<ConnectedDevice> devices, string? triggerDeviceId)
        {
            ValidateEffectFields();
            ValidateEffectOptions();
            var target = BuildEffectTarget(devices, triggerDeviceId);

            var effect = new ConnectedDeviceEventRuleEffect
            {
                Id = Id, Type = Type, Enabled = Enabled, Required = Required,
                DelaySeconds = DelayEnabled ? DelaySeconds : null,
                Label = string.IsNullOrWhiteSpace(Label) ? null : Label.Trim(),
                AdditionalProperties = OriginalEffect?.Type == Type ? OriginalEffect.AdditionalProperties : null,
                Delivery = Delivery,
                Title = IsMessageEffect && !string.IsNullOrWhiteSpace(Title) ? Title.Trim() : null,
                Message = IsMessageEffect && !string.IsNullOrWhiteSpace(Message) ? Message.Trim() : null,
                Instructions = IsRunAi ? Instructions.Trim() : null,
                Notify = Type == PostMessageEffect ? Notify : null,
                NotifyOnCompletion = IsRunAi ? Notify : null,
                IncludeEventMedia = CanIncludeEventMedia ? IncludeEventMedia : null,
                Target = target,
                Action = IsDeviceAction ? Action.Trim() : null,
                Payload = BuildPayload(), RequiredPermission = IsDeviceAction ? RequiredPermission : null,
                TimeoutMs = IsDeviceAction ? TimeoutMs : null,
            };

            ApplyCameraOptions(effect);
            return effect;
        }

        private void ApplyCameraOptions(ConnectedDeviceEventRuleEffect effect)
        {
            if (IsCamera)
            {
                effect.Operation = Operation;
                effect.SourceId = SourceId;
                effect.ProfileId = ProfileId;
                effect.MaximumSeconds = MaximumSeconds;
            }

            if (IsCameraAnalysis)
            {
                effect.Prompt = Prompt.Trim();
                effect.FrameCount = FrameCount;
                effect.RetainEvidence = RetainEvidence;
            }
        }

        private ConnectedDeviceEventRuleEffectTarget? BuildEffectTarget(IEnumerable<ConnectedDevice> devices, string? triggerDeviceId)
        {
            var targetId = TargetDevice?.Id ?? OriginalTargetDeviceId;
            if ((IsDeviceAction || IsCamera) && IsSpecificDeviceTarget &&
                !devices.Any(device => device.Id == targetId && device.Status != "revoked"))
                throw new InvalidOperationException("The saved target is unavailable. Choose a target device or the event device.");
            if (IsCamera && Enabled) ValidateCamera(devices, triggerDeviceId);
            ConnectedDeviceEventRuleEffectTarget? target = null;
            if (IsDeviceAction || IsCamera)
            {
                target = new ConnectedDeviceEventRuleEffectTarget
                {
                    Kind = TargetKind,
                    DeviceId = IsSpecificDeviceTarget ? targetId : null,
                    AdditionalProperties = OriginalEffect?.Target?.Kind == TargetKind ? OriginalEffect.Target.AdditionalProperties : null,
                };
            }

            return target;
        }

        private void ValidateEffectOptions()
        {
            if (IsRunAi && (string.IsNullOrWhiteSpace(Instructions) || Instructions.Length > 8000))
                throw new InvalidOperationException("AI instructions must contain 1 to 8,000 characters.");
            if (IsDeviceAction && (string.IsNullOrWhiteSpace(Action) || TimeoutMs is < 500 or > 120000))
                throw new InvalidOperationException("Choose an action and a timeout between 500 and 120,000 milliseconds.");
            if ((IsDeviceAction || IsCamera) && TargetKind is not ("device" or EventDeviceTarget))
                throw new InvalidOperationException("Choose a supported effect target.");
        }

        private void ValidateEffectFields()
        {
            if (Type is not (NotifyEffect or PostMessageEffect or RunAiEffect or InvokeDeviceActionEffect or RealtimeMediaEffect))
                throw new InvalidOperationException("This rule contains an unsupported effect. Keep it unchanged using a compatible client.");
            if (Id.Length > 80 || Label.Trim().Length > 120 || Title.Trim().Length > 160 || Message.Trim().Length > 4000 || Action.Trim().Length > 160)
                throw new InvalidOperationException("An effect field exceeds its supported length.");
            if (IsDeviceAction && RequiredPermission is not ("read" or WritePermission or "shell" or "gui"))
                throw new InvalidOperationException("Choose a supported action permission.");
            if (IsMessageEffect && !DeliveryOptions.Contains(Delivery)) throw new InvalidOperationException("Choose a supported message destination.");
            if (DelayEnabled && DelaySeconds is not (>= 1 and <= 300))
                throw new InvalidOperationException("Effect delay must be between 1 and 300 seconds.");
        }

        public IEnumerable<Gaia.Sdk.Contracts.Models.RealtimeMedia.RealtimeMediaSourceDescriptor> GetCameraSources(IEnumerable<ConnectedDevice> devices, string? triggerDeviceId)
        {
            var targetId = IsSpecificDeviceTarget ? TargetDevice?.Id ?? OriginalTargetDeviceId : triggerDeviceId;
            return devices.Where(device => device.Status != "revoked" && (targetId == null || device.Id == targetId))
                .SelectMany(device => device.RealtimeMediaSources ?? device.LatestConnection?.RealtimeMediaSources ?? new())
                .Where(source => source.PublisherModes.Contains("whip"));
        }

        private void ValidateCamera(IEnumerable<ConnectedDevice> devices, string? triggerDeviceId)
        {
            if (Operation is not (StartStreamOperation or "start_recording" or "analyze_stream"))
                throw new InvalidOperationException("Choose a supported camera operation.");
            if (!GetCameraSources(devices, triggerDeviceId).Any(source => source.SourceId == SourceId && source.Profiles.Any(profile => profile.Id == ProfileId)))
                throw new InvalidOperationException("Choose a source and WHIP profile currently advertised by the target device.");
            if (MaximumSeconds is < 30 or > 1800)
                throw new InvalidOperationException("Camera duration must be between 30 and 1,800 seconds.");
            if (IsCameraAnalysis && (FrameCount is < 1 or > 5 || string.IsNullOrWhiteSpace(Prompt) || Prompt.Length > 8000))
                throw new InvalidOperationException("Camera analysis needs 1 to 5 frames and a prompt containing 1 to 8,000 characters.");
        }

        public JsonElement? BuildPayload()
        {
            if (!IsDeviceAction) return null;
            var sameAction = OriginalAction == Action.Trim();
            if (!HasParameters) return sameAction ? OriginalPayload?.Clone() : null;
            if (sameAction && OriginalPayload is { ValueKind: not JsonValueKind.Object and not JsonValueKind.Null })
                throw new InvalidOperationException("This action has a structured payload that cannot be edited with these controls.");
            var payload = sameAction && OriginalPayload is { ValueKind: JsonValueKind.Object } original
                ? original.EnumerateObject().ToDictionary(property => property.Name, property => (object?)property.Value.Clone())
                : new Dictionary<string, object?>();
            foreach (var parameter in Parameters)
            {
                payload.Remove(parameter.Name);
                var value = parameter.ToPayloadValue();
                if (value != null) payload[parameter.Name] = value;
            }
            return JsonSerializer.SerializeToElement(payload);
        }
    }

    public sealed class ConnectedDeviceRuleConditionForm : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private const string EqualsOperator = "equals";
        private const string GreaterThanOperator = "greater_than";
        private const string PreservedOperator = "preserved";

        private string _mode = "none";
        private string _path = string.Empty;
        private string _value = string.Empty;
        private string _valueType = "string";
        public ConnectedDeviceEventRuleCondition? Original { get; private set; }
        public string Mode { get => _mode; set { if (SetProperty(ref _mode, value)) { OnPropertyChanged(nameof(IsEditable)); OnPropertyChanged(nameof(IsPreserved)); } } }
        public string Path { get => _path; set => SetProperty(ref _path, value); }
        public string Value { get => _value; set => SetProperty(ref _value, value); }
        public string ValueType { get => _valueType; set => SetProperty(ref _valueType, value); }
        public bool IsEditable => Mode is EqualsOperator or GreaterThanOperator or "less_than";
        public bool IsPreserved => Mode == PreservedOperator;
        public IReadOnlyList<string> Modes { get; } = new[] { "none", EqualsOperator, GreaterThanOperator, "less_than", PreservedOperator };
        public IReadOnlyList<string> ValueTypes { get; } = new[] { "string", "number", "boolean" };
        public void Load(ConnectedDeviceEventRuleCondition? condition)
        {
            Original = condition;
            Mode = condition?.Operator switch { null => "none", "payload_equals" => EqualsOperator, "number_greater_than" => GreaterThanOperator, "number_less_than" => "less_than", _ => PreservedOperator };
            Path = condition?.Path ?? string.Empty;
            var value = JsonSerializer.SerializeToElement(condition?.Value);
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                ValueType = "boolean";
            else if (value.ValueKind == JsonValueKind.Number)
                ValueType = "number";
            else
                ValueType = "string";
            Value = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
            if (condition != null && value.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null) Mode = PreservedOperator;
        }
        public ConnectedDeviceEventRuleCondition? Build()
        {
            if (Mode == "none") return null;
            if (Mode == PreservedOperator) return Original ?? throw new InvalidOperationException("There is no saved condition to preserve.");
            if (!IsEditable || string.IsNullOrWhiteSpace(Path) || Path.Trim().Length > 200) throw new InvalidOperationException("Choose a condition and a payload path of 1 to 200 characters.");
            object value = Value;
            if (Mode != EqualsOperator || ValueType == "number")
            {
                if (!double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                    throw new InvalidOperationException("The condition needs a valid number.");
                value = number;
            }
            else if (ValueType == "boolean")
            {
                if (!bool.TryParse(Value, out var boolean)) throw new InvalidOperationException("The condition needs true or false.");
                value = boolean;
            }
            var operation = Mode switch { EqualsOperator => "payload_equals", GreaterThanOperator => "number_greater_than", _ => "number_less_than" };
            return new ConnectedDeviceEventRuleCondition { Operator = operation, Path = Path.Trim(), Value = value, AdditionalProperties = Original?.Operator == operation ? Original.AdditionalProperties : null };
        }
    }

    public sealed partial class SettingsPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
    {
        private const string CommandsTab = "commands";
        private const string DefaultProviderLabel = "Provider default";
        private const string EmailDeliveryUnavailableMessage = "Account email changes require outbound email delivery on this deployment.";
        private const string LocalAgentTab = "local_agent";
        private const string MissingEmailLabel = "Email unavailable";
        private const string MissingNameLabel = "Name not set";
        private const string NotifyEffect = "notify";
        private const string OverviewTab = "overview";
        private const string RevokedStatus = "revoked";

        private readonly IDialogService? _dialogService;
        private readonly IConversationService? _conversationService;
        private int _conversationNavigationRevision;
        private bool _revocationPending;
        private readonly IUserSettingsService _userSettingsService;
        private readonly INavigationService _navigationService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IPromptsService _promptsService;
        private readonly IDefaultPromptResolver _defaultPromptResolver;
        private readonly ILoggerService _loggerService;
        private readonly IModelManagerService _modelManagerService;
        private readonly IVoiceService _voiceService;
        private readonly IRealtimeProviderService _realtimeProviderService;
        private readonly IAuthService _authService;
        private readonly IIntegrationsService _integrationsService;
        private readonly IDispatcherService _dispatcherService;
        private readonly IAppSettingsService _appSettingsService;
        private readonly IWindowsClipboardService _windowsClipboardService;
        private readonly IUserSessionService _userSessionService;
        private readonly INotificationService _notificationService;
        private readonly IConnectedDevicesService _connectedDevicesService;
        private readonly ILocalAgentProcessService _localAgentProcessService;
        private readonly ILocalAgentStartOptionsProvider _localAgentStartOptionsProvider;
        private readonly ILocalAgentStartupTaskService _localAgentStartupTaskService;

        // In your original snippet this existed but wasn't injected. We keep it optional to avoid breaking DI.
        private readonly IInAppNotificationService? _appNotificationService;

        private ObservableCollection<string> _models = new();
        private ObservableCollection<string> _imageModels = new();
        private ObservableCollection<string> _voiceNames = new();
        private ObservableCollection<string> _speechModels = new();
        private ObservableCollection<string> _speechProviders = new();
        private ObservableCollection<RealtimeProviderInfoDto> _realtimeProviders = new();
        private ObservableCollection<RealtimeVoiceInfoDto> _realtimeVoices = new();
        private RealtimeProviderInfoDto? _selectedRealtimeProvider;
        private List<VoiceModelDto> _voiceModels = [];
        private VoiceModelDto? _selectedVoiceModel;
        private RealtimeVoiceInfoDto? _selectedRealtimeVoice;

        private ObservableCollection<ApiPrompt> _prompts = new();
        private ObservableCollection<NotificationPreferenceRowViewModel> _notificationPreferenceRows = new();
        private ObservableCollection<ConnectedDeviceViewModel> _connectedDevices = new();
        private ObservableCollection<ConnectedDeviceEventRuleViewModel> _connectedDeviceEventRules = new();
        private ObservableCollection<ConnectedDeviceEventViewModel> _connectedDeviceEvents = new();
        private ObservableCollection<ConnectedDeviceEventViewModel> _connectedDeviceFleetEvents = new();
        private ObservableCollection<ConnectedDeviceCommandHistoryItemViewModel> _connectedDeviceCommands = new();
        private ObservableCollection<string> _connectedDeviceRuleEventTypeOptions = new();
        private ObservableCollection<ConnectedDeviceRuleEffectFormViewModel> _connectedDeviceRuleEffects = new();
        private ObservableCollection<string> _connectedDeviceRuleActionOptions = new();
        private ObservableCollection<ConnectedDeviceRuntime> _connectedDeviceRuntimes = new();
        private ConnectedDeviceRuntime? _selectedConnectedDeviceRuntime;
        private IReadOnlyList<ConnectedDevice> _latestConnectedDevices = Array.Empty<ConnectedDevice>();
        private IReadOnlyList<ConnectedDevice> _latestDisplayConnectedDevices = Array.Empty<ConnectedDevice>();
        private IReadOnlyDictionary<string, IReadOnlyList<ConnectedDeviceEvent>> _latestConnectedDeviceEvents = new Dictionary<string, IReadOnlyList<ConnectedDeviceEvent>>();
        private ObservableCollection<ConnectedDeviceEnrollment> _connectedDeviceEnrollments = new();


        private string? _promptTitle;
        private int _defaultPromptVariableCount;
        private bool _defaultPromptNeedsValues;
        private bool _isFlyoutOpen;
        private string _sessionConnectionStatusText = "Disconnected";
        private string _currentUserName = MissingNameLabel;
        private string _currentUserEmail = MissingEmailLabel;
        private string _currentUserStatusText = "Loading account...";
        private AccountEmailChangeEligibleEmailDto? _selectedAccountEmailCandidate;
        private string _accountEmailChangeStatusText = "Checking account email options...";
        private bool _hasEligibleAccountEmails;
        private bool _hasPendingAccountEmailChange;
        private bool _isAccountEmailChangeAvailable;
        private bool _isAccountEmailChangeLoading = true;
        private bool _isAccountEmailChangeBusy;
        private string _integrationSummary = "Loading connected accounts…";
        private string _realtimeProviderStatusMessage = string.Empty;
        private bool _isLoadingRealtimeProviders;
        private string _connectedDevicesStatusText = string.Empty;
        private bool _showRevokedConnectedDevices;
        private int _revokedConnectedDeviceCount;
        private string _localAgentProcessStatusText = "Stopped";
        private string _localAgentLastIssueText = string.Empty;
        private bool _hasLocalAgentLastIssue;
        private bool _isLoadingConnectedDevices;
        private bool _isApplyingLocalAgentStartupTaskSetting;
        private bool _isConnectedDeviceEnrollmentOpen;
        private bool _isConnectedDeviceRuleDialogOpen;
        private bool _isConnectedDeviceEventsDialogOpen;
        private bool _isLoadingConnectedDeviceEvents;
        private bool _isLoadingMoreConnectedDeviceEvents;
        private const int ConnectedDeviceEventsPageSize = 50;
        private const int ConnectedDeviceCommandsPageSize = 50;
        private const string CustomLocalAgentRuntimeName = "__custom_local_agent_runtime__";
        private const string CustomLocalAgentRuntimeDisplayName = "Custom local-agent runtime...";
        private static readonly Regex ConnectedDeviceRuntimeNamePattern = new("^[A-Za-z0-9._:-]+$", RegexOptions.NonBacktracking);
        private int _connectedDeviceEventsOffset;
        private int _connectedDeviceFleetEventsOffset;
        private int _connectedDeviceCommandsOffset;
        private bool _hasMoreConnectedDeviceEvents;
        private bool _hasMoreConnectedDeviceFleetEvents;
        private bool _hasMoreConnectedDeviceCommands;
        private string _connectedDeviceEventsStatusText = string.Empty;
        private string _connectedDeviceFleetEventsStatusText = string.Empty;
        private string _connectedDeviceCommandsStatusText = string.Empty;
        private string _selectedConnectedDevicesFleetTab = OverviewTab;
        private ConnectedDeviceViewModel? _selectedConnectedDeviceEventsDevice;
        private ConnectedDeviceViewModel? _selectedConnectedDeviceCommandsDevice;
        private bool _isLoadingConnectedDeviceFleetEvents;
        private bool _isLoadingMoreConnectedDeviceFleetEvents;
        private bool _isLoadingConnectedDeviceCommands;
        private bool _isLoadingMoreConnectedDeviceCommands;
        private bool _isCreatingConnectedDeviceEnrollment;
        private bool _hasConnectedDeviceEnrollmentResult;
        private bool _isCustomConnectedDeviceEnrollmentRuntime;
        private string _connectedDeviceEnrollmentLabel = string.Empty;
        private string _connectedDeviceEnrollmentDeviceKind = string.Empty;
        private string _connectedDeviceEnrollmentRuntime = string.Empty;
        private string _connectedDeviceEnrollmentDeviceName = string.Empty;
        private int _connectedDeviceEnrollmentExpiresInMinutes = 10;
        private string _connectedDeviceEnrollmentCode = string.Empty;
        private string _connectedDeviceEnrollmentCommand = string.Empty;
        private string _connectedDeviceEnrollmentStartCommand = string.Empty;
        private string _connectedDeviceEnrollmentStatusText = string.Empty;
        private string _connectedDeviceEnrollmentRuntimePlaceholder = "pi, robot_arm, lights_bridge";
        private string _connectedDeviceEnrollmentDeviceNamePlaceholder = "Optional, for example workbench-pi";
        private string _connectedDeviceRotationKey = string.Empty;
        private string _connectedDeviceRotationImportCommand = string.Empty;
        private string _connectedDeviceRotationStatusText = string.Empty;
        private bool _hasConnectedDeviceRotationResult;
        private string _connectedDeviceRuleStatusText = string.Empty;
        private string _connectedDeviceRuleId = string.Empty;
        private string _connectedDeviceRuleName = string.Empty;
        private string _connectedDeviceRuleEventType = "sensor.motion.detected";
        private int _connectedDeviceRuleCooldownSeconds = 300;
        private int _connectedDeviceRuleFailureBackoffSeconds = 60;
        private int _connectedDeviceRuleHourlyAttemptLimit = 12;
        private bool _connectedDeviceRuleEnabled = true;
        private ConnectedDeviceViewModel? _selectedConnectedDeviceRuleDevice;
        private ConnectedDeviceRuleEffectFormViewModel? _selectedConnectedDeviceRuleEffect;
        private string _newConnectedDeviceRuleEffectType = NotifyEffect;
        private bool _isSavingConnectedDeviceRule;
        private string? _originalRuleTriggerDeviceId;
        private string? RuleTriggerDeviceId => SelectedConnectedDeviceRuleDevice?.Id ?? _originalRuleTriggerDeviceId;
        private ConnectedDeviceViewModel? _eventFilterDevice;
        private ConnectedDeviceViewModel? _commandFilterDevice;
        private string _eventFilterType = string.Empty;
        private string _eventFilterSeverity = "all";
        private bool _eventFilterHasMedia;
        private string _commandFilterStatus = "all";
        private string _commandFilterAction = string.Empty;
        private string _commandFilterRuntime = "all";
        private int _eventsQueryRevision;
        private int _commandsQueryRevision;
        private int _failedCommandSnapshotCount;
        private (string? DeviceId, string? EventType, string? Severity, bool? HasMedia, DateTimeOffset? From, DateTimeOffset? To) _eventQuery;
        private (string? DeviceId, string? Status, string? Action, string? Runtime, DateTimeOffset? From, DateTimeOffset? To) _commandQuery;
        public ConnectedDeviceHistoryRange EventHistoryRange { get; } = new();
        public ConnectedDeviceHistoryRange CommandHistoryRange { get; } = new();
        public ConnectedDeviceViewModel? EventFilterDevice { get => _eventFilterDevice; set => SetProperty(ref _eventFilterDevice, value); }
        public ConnectedDeviceViewModel? CommandFilterDevice { get => _commandFilterDevice; set => SetProperty(ref _commandFilterDevice, value); }
        public string EventFilterType { get => _eventFilterType; set => SetProperty(ref _eventFilterType, value); }
        public string EventFilterSeverity { get => _eventFilterSeverity; set => SetProperty(ref _eventFilterSeverity, value); }
        public bool EventFilterHasMedia { get => _eventFilterHasMedia; set => SetProperty(ref _eventFilterHasMedia, value); }
        public string CommandFilterStatus { get => _commandFilterStatus; set => SetProperty(ref _commandFilterStatus, value); }
        public string CommandFilterAction { get => _commandFilterAction; set => SetProperty(ref _commandFilterAction, value); }
        public string CommandFilterRuntime { get => _commandFilterRuntime; set => SetProperty(ref _commandFilterRuntime, value); }
        public IReadOnlyList<string> EventSeverities { get; } = new[] { "all", "info", "warn", "error" };
        public IReadOnlyList<string> CommandStatuses { get; } = new[] { "all", "attention", "queued", "delivered", "pending", "leased", "success", "succeeded", "failed", "error", "timeout", "blocked", "expired", "canceled" };
        public IReadOnlyList<string> CommandRuntimes { get; } = new[] { "all", LocalAgentTab, "embedded_http" };
        public ConnectedDeviceRuleConditionForm RuleCondition { get; } = new();
        private string _connectedDeviceEnrollmentTransport = "local_agent_websocket";
        public string ConnectedDeviceEnrollmentTransport { get => _connectedDeviceEnrollmentTransport; set => SetProperty(ref _connectedDeviceEnrollmentTransport, value); }
        public ObservableCollection<string> ConnectedDeviceEnrollmentTransports { get; } = new();

        // “latest wins” guard for LoadVoicesAsync to avoid out-of-order updates
        private int _voicesRequestVersion;

        public SettingsPageViewModel(
            IUserSettingsService userSettingsService,
            INavigationService navigationService,
            IEventAggregator eventAggregator,
            IPromptsService promptsService,
            IDefaultPromptResolver defaultPromptResolver,
            ILoggerService loggerService,
            IModelManagerService modelManagerService,
            IVoiceService voiceService,
            IRealtimeProviderService realtimeProviderService,
            IAuthService authService,
            IIntegrationsService integrationsService,
            IDispatcherService dispatcherService,
            IAppSettingsService appSettingsService,
            IWindowsClipboardService windowsClipboardService,
            IUserSessionService userSessionService,
            INotificationService notificationService,
            IConnectedDevicesService connectedDevicesService,
            ILocalAgentProcessService localAgentProcessService,
            ILocalAgentStartOptionsProvider localAgentStartOptionsProvider,
            ILocalAgentStartupTaskService localAgentStartupTaskService)
            : this(
                  userSettingsService,
                  navigationService,
                  eventAggregator,
                  promptsService,
                  defaultPromptResolver,
                  loggerService,
                  modelManagerService,
                  voiceService,
                  realtimeProviderService,
                  authService,
                  integrationsService,
                  dispatcherService,
                  appSettingsService,
                  windowsClipboardService,
                  userSessionService,
                  notificationService,
                  connectedDevicesService,
                  localAgentProcessService,
                  localAgentStartOptionsProvider,
                  localAgentStartupTaskService,
                  appNotificationService: null)
        {
        }

        // Optional overload: if you register IInAppNotificationService in DI later, it will use this automatically
        public SettingsPageViewModel(
            IUserSettingsService userSettingsService,
            INavigationService navigationService,
            IEventAggregator eventAggregator,
            IPromptsService promptsService,
            IDefaultPromptResolver defaultPromptResolver,
            ILoggerService loggerService,
            IModelManagerService modelManagerService,
            IVoiceService voiceService,
            IRealtimeProviderService realtimeProviderService,
            IAuthService authService,
            IIntegrationsService integrationsService,
            IDispatcherService dispatcherService,
            IAppSettingsService appSettingsService,
            IWindowsClipboardService windowsClipboardService,
            IUserSessionService userSessionService,
            INotificationService notificationService,
            IConnectedDevicesService connectedDevicesService,
            ILocalAgentProcessService localAgentProcessService,
            ILocalAgentStartOptionsProvider localAgentStartOptionsProvider,
            ILocalAgentStartupTaskService localAgentStartupTaskService,
            IInAppNotificationService? appNotificationService,
            IDialogService? dialogService = null,
            IConversationService? conversationService = null
            )
        {
            _userSettingsService = userSettingsService ?? throw new ArgumentNullException(nameof(userSettingsService));
            _conversationService = conversationService;
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            _eventAggregator = eventAggregator ?? throw new ArgumentNullException(nameof(eventAggregator));
            _promptsService = promptsService ?? throw new ArgumentNullException(nameof(promptsService));
            _defaultPromptResolver = defaultPromptResolver ?? throw new ArgumentNullException(nameof(defaultPromptResolver));
            _loggerService = loggerService ?? throw new ArgumentNullException(nameof(loggerService));
            _modelManagerService = modelManagerService ?? throw new ArgumentNullException(nameof(modelManagerService));
            _voiceService = voiceService ?? throw new ArgumentNullException(nameof(voiceService));
            _realtimeProviderService = realtimeProviderService ?? throw new ArgumentNullException(nameof(realtimeProviderService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _integrationsService = integrationsService ?? throw new ArgumentNullException(nameof(integrationsService));
            _dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            _appSettingsService = appSettingsService ?? throw new ArgumentNullException(nameof(appSettingsService));
            _windowsClipboardService = windowsClipboardService ?? throw new ArgumentNullException(nameof(windowsClipboardService));
            _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
            _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
            _connectedDevicesService = connectedDevicesService ?? throw new ArgumentNullException(nameof(connectedDevicesService));
            _localAgentProcessService = localAgentProcessService ?? throw new ArgumentNullException(nameof(localAgentProcessService));
            _localAgentStartOptionsProvider = localAgentStartOptionsProvider ?? throw new ArgumentNullException(nameof(localAgentStartOptionsProvider));
            _localAgentStartupTaskService = localAgentStartupTaskService ?? throw new ArgumentNullException(nameof(localAgentStartupTaskService));
            _appNotificationService = appNotificationService;
            _dialogService = dialogService;

            Models = new ObservableCollection<string>();
            ImageModels = new ObservableCollection<string>();
            VoiceNames = new ObservableCollection<string>();
            SpeechProviders = new ObservableCollection<string>();
            SpeechModels = new ObservableCollection<string>();
            RealtimeProviders = new ObservableCollection<RealtimeProviderInfoDto>();
            RealtimeVoices = new ObservableCollection<RealtimeVoiceInfoDto>();

            Prompts = new ObservableCollection<ApiPrompt>();
            NotificationPreferenceRows = new ObservableCollection<NotificationPreferenceRowViewModel>();
            ConnectedDevices = new ObservableCollection<ConnectedDeviceViewModel>();
            ConnectedDeviceEventRules = new ObservableCollection<ConnectedDeviceEventRuleViewModel>();
            ConnectedDeviceRuntimes = new ObservableCollection<ConnectedDeviceRuntime>();
            AuthorizationSessions = new ObservableCollection<AuthorizationSessionDto>();

            _eventAggregator.OAuthCallbackReceived += EventAggregator_OAuthCallbackReceived;
            _userSessionService.ConnectionStateChanged += UserSessionService_ConnectionStateChanged;
            _notificationService.StateChanged += NotificationService_StateChanged;
            _localAgentProcessService.StateChanged += LocalAgentProcessService_StateChanged;
            _localAgentProcessService.DeviceRegistered += LocalAgentProcessService_DeviceRegistered;
            SessionConnectionStatusText = MapConnectionState(_userSessionService.ConnectionState);
            LocalAgentProcessStatusText = MapLocalAgentState(_localAgentProcessService.State);

            LoadVoicesCommand = new AsyncRelayCommand(LoadVoicesAsync);

            LogoutCommand = new AsyncRelayCommand(Logout);
            RefreshAuthorizationSessionsCommand = new AsyncRelayCommand(LoadAuthorizationSessionsAsync);
            RevokeOtherAuthorizationSessionsCommand = new AsyncRelayCommand(RevokeOtherAuthorizationSessionsAsync);
            RevokeAllAuthorizationSessionsCommand = new AsyncRelayCommand(RevokeAllAuthorizationSessionsAsync);
            RequestAccountEmailChangeCommand = new AsyncRelayCommand(RequestAccountEmailChangeAsync);
            ResendAccountEmailChangeCommand = new AsyncRelayCommand(ResendAccountEmailChangeAsync);
            CancelAccountEmailChangeCommand = new AsyncRelayCommand(CancelAccountEmailChangeAsync);
            ReauthenticateForAccountEmailChangeCommand = new AsyncRelayCommand(ReauthenticateForAccountEmailChangeAsync);
            ReconnectRealtimeSessionCommand = new AsyncRelayCommand(ReconnectRealtimeSessionAsync);
            SaveNotificationPreferencesCommand = new AsyncRelayCommand(SaveNotificationPreferencesAsync);
            OpenConnectedDevicesPageCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => _navigationService.NavigateTo(NavigationPageKeys.ConnectedDevicesPage));
            OpenIntegrationsSettingsCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => _navigationService.NavigateTo(NavigationPageKeys.IntegrationsSettingsPage));
            OpenAccountAccessCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => _navigationService.NavigateTo(NavigationPageKeys.AccountAccessPage));
            OpenToolsSettingsCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => _navigationService.NavigateTo(NavigationPageKeys.ToolsSettingsPage));
            RetryRealtimeProvidersCommand = new AsyncRelayCommand(LoadRealtimeProvidersAsync);
            RefreshConnectedDevicesCommand = new AsyncRelayCommand(() => LoadConnectedDevicesAsync(showLoading: true));
            ToggleRevokedConnectedDevicesCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => ShowRevokedConnectedDevices = !ShowRevokedConnectedDevices);
            StartLocalAgentCommand = new AsyncRelayCommand(StartLocalAgentAsync);
            StopLocalAgentCommand = new AsyncRelayCommand(StopLocalAgentAsync);
            DisconnectConnectedDeviceCommand = new AsyncRelayCommand<ConnectedDeviceViewModel>(DisconnectConnectedDeviceAsync);
            RevokeConnectedDeviceCommand = new AsyncRelayCommand<ConnectedDeviceViewModel>(RevokeConnectedDeviceAsync);
            RotateConnectedDeviceCredentialCommand = new AsyncRelayCommand<ConnectedDeviceViewModel>(RotateConnectedDeviceCredentialAsync);
            OpenConnectedDeviceEventsCommand = new AsyncRelayCommand<ConnectedDeviceViewModel>(OpenConnectedDeviceEventsAsync);
            LoadMoreConnectedDeviceEventsCommand = new AsyncRelayCommand(LoadMoreConnectedDeviceEventsAsync);
            SelectConnectedDevicesFleetTabCommand = new AsyncRelayCommand<string>(SelectConnectedDevicesFleetTabAsync);
            OpenConnectedDeviceCommandsCommand = new AsyncRelayCommand<ConnectedDeviceViewModel>(OpenConnectedDeviceCommandsAsync);
            LoadMoreConnectedDeviceFleetEventsCommand = new AsyncRelayCommand(LoadMoreConnectedDeviceFleetEventsAsync);
            LoadMoreConnectedDeviceCommandsCommand = new AsyncRelayCommand(LoadMoreConnectedDeviceCommandsAsync);
            OpenConnectedDeviceEnrollmentCommand = new AsyncRelayCommand(OpenConnectedDeviceEnrollmentAsync);
            CloseConnectedDeviceEnrollmentCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => IsConnectedDeviceEnrollmentOpen = false);
            CreateConnectedDeviceEnrollmentCommand = new AsyncRelayCommand(CreateConnectedDeviceEnrollmentAsync);
            CopyConnectedDeviceEnrollmentCodeCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => CopyEnrollmentText(ConnectedDeviceEnrollmentCode, "Pairing code copied."));
            CopyConnectedDeviceEnrollmentCommandCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => CopyEnrollmentText(ConnectedDeviceEnrollmentCommand, "Enroll command copied."));
            CopyConnectedDeviceEnrollmentStartCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => CopyEnrollmentText(ConnectedDeviceEnrollmentStartCommand, "Start command copied."));
            RevokeConnectedDeviceEnrollmentCommand = new AsyncRelayCommand<ConnectedDeviceEnrollment>(RevokeConnectedDeviceEnrollmentAsync);
            CopyConnectedDeviceRotationKeyCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => CopyEnrollmentText(ConnectedDeviceRotationKey, "Device key copied."));
            CopyConnectedDeviceRotationImportCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => CopyEnrollmentText(ConnectedDeviceRotationImportCommand, "Import command copied."));
            SaveConnectedDeviceRuleCommand = new AsyncRelayCommand(SaveConnectedDeviceRuleAsync);
            NewConnectedDeviceRuleCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(OpenNewConnectedDeviceRuleDialog);
            AddConnectedDeviceRuleEffectCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(AddConnectedDeviceRuleEffect);
            RemoveConnectedDeviceRuleEffectCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<ConnectedDeviceRuleEffectFormViewModel>(RemoveConnectedDeviceRuleEffect);
            MoveConnectedDeviceRuleEffectUpCommand = new RelayCommand<ConnectedDeviceRuleEffectFormViewModel>(effect => MoveRuleEffect(effect, -1));
            MoveConnectedDeviceRuleEffectDownCommand = new RelayCommand<ConnectedDeviceRuleEffectFormViewModel>(effect => MoveRuleEffect(effect, 1));
            ClearConnectedDeviceRuleDeviceCommand = new RelayCommand(() => { _originalRuleTriggerDeviceId = null; SelectedConnectedDeviceRuleDevice = null; });
            OpenConnectedDeviceMediaCommand = new RelayCommand<string>(mediaId => { if (!string.IsNullOrWhiteSpace(mediaId)) _navigationService.NavigateTo(NavigationPageKeys.LibraryPage, mediaId); });
            OpenConnectedDeviceConversationCommand = new AsyncRelayCommand<string>(OpenConnectedDeviceConversationAsync);
            ApplyConnectedDeviceEventFiltersCommand = new AsyncRelayCommand(() => LoadConnectedDeviceFleetEventsAsync(false));
            ApplyConnectedDeviceCommandFiltersCommand = new AsyncRelayCommand(() => OpenConnectedDeviceCommandsAsync(CommandFilterDevice));
            ClearConnectedDeviceEventFiltersCommand = new AsyncRelayCommand(() => { EventFilterDevice = null; EventFilterType = string.Empty; EventFilterSeverity = "all"; EventFilterHasMedia = false; EventHistoryRange.Clear(); return LoadConnectedDeviceFleetEventsAsync(false); });
            ClearConnectedDeviceCommandFiltersCommand = new AsyncRelayCommand(() => { CommandFilterStatus = "all"; CommandFilterAction = string.Empty; CommandFilterRuntime = "all"; CommandHistoryRange.Clear(); return OpenConnectedDeviceCommandsAsync(null); });
            EditConnectedDeviceRuleCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<ConnectedDeviceEventRuleViewModel>(EditConnectedDeviceRule);
            ToggleConnectedDeviceRuleCommand = new AsyncRelayCommand<ConnectedDeviceEventRuleViewModel>(ToggleConnectedDeviceRuleAsync);
            DeleteConnectedDeviceRuleCommand = new AsyncRelayCommand<ConnectedDeviceEventRuleViewModel>(DeleteConnectedDeviceRuleAsync);
            _ = SafeRunAsync(SyncLocalAgentStartupTaskSettingAsync, "SyncLocalAgentStartupTaskSettingAsync");
        }

        public void Dispose()
        {
            ++_conversationNavigationRevision;
            ++_eventsQueryRevision;
            ++_commandsQueryRevision;
            _eventAggregator.OAuthCallbackReceived -= EventAggregator_OAuthCallbackReceived;
            _userSessionService.ConnectionStateChanged -= UserSessionService_ConnectionStateChanged;
            _notificationService.StateChanged -= NotificationService_StateChanged;
            _localAgentProcessService.StateChanged -= LocalAgentProcessService_StateChanged;
            _localAgentProcessService.DeviceRegistered -= LocalAgentProcessService_DeviceRegistered;
        }

        private void NotificationService_StateChanged(object? sender, EventArgs e)
        {
            _ = _dispatcherService.RunOnUIThreadAsync(SyncNotificationPreferencesFromService);
        }

        private void UserSessionService_ConnectionStateChanged(object? sender, UserSessionConnectionStateChangedEvent e)
        {
            _ = _dispatcherService.RunOnUIThreadAsync(() =>
            {
                SessionConnectionStatusText = MapConnectionState(e.State);
            });
        }

        private void LocalAgentProcessService_StateChanged(object? sender, LocalAgentProcessStateChangedEventArgs e)
        {
            _ = _dispatcherService.RunOnUIThreadAsync(() =>
            {
                LocalAgentProcessStatusText = string.IsNullOrWhiteSpace(e.Message)
                    ? MapLocalAgentState(e.State)
                    : e.Message;
                var issue = BuildLocalAgentIssueText(e);
                LocalAgentLastIssueText = issue;
                HasLocalAgentLastIssue = !string.IsNullOrWhiteSpace(issue);

                if (e.State is LocalAgentProcessState.Running or LocalAgentProcessState.Stopped or LocalAgentProcessState.Error or LocalAgentProcessState.Unavailable)
                {
                    _ = SafeRunAsync(() => LoadConnectedDevicesAsync(showLoading: false), "LoadConnectedDevicesAsync (LocalAgentProcessService_StateChanged)");
                }
            });
        }

        private void LocalAgentProcessService_DeviceRegistered(object? sender, LocalAgentDeviceRegisteredEventArgs e)
        {
            _ = SafeRunAsync(() => LoadConnectedDevicesAsync(showLoading: false), "LoadConnectedDevicesAsync (LocalAgentProcessService_DeviceRegistered)");
        }

        private void EventAggregator_OAuthCallbackReceived(object? sender, OAuthCallbackReceivedEvent e)
        {
            _ = SafeRunAsync(LoadSettingsCatalogSummariesAsync, "LoadSettingsCatalogSummariesAsync (OAuthCallbackReceived)");
        }

        private async Task SafeRunAsync(Func<Task> action, string context)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Unhandled error in {context}");
            }
        }

        public ICommand LoadVoicesCommand { get; }
        public ICommand LogoutCommand { get; }
        public ICommand RefreshAuthorizationSessionsCommand { get; }
        public ICommand RevokeOtherAuthorizationSessionsCommand { get; }
        public ICommand RevokeAllAuthorizationSessionsCommand { get; }
        public ICommand RequestAccountEmailChangeCommand { get; }
        public ICommand ResendAccountEmailChangeCommand { get; }
        public ICommand CancelAccountEmailChangeCommand { get; }
        public ICommand ReauthenticateForAccountEmailChangeCommand { get; }
        public ObservableCollection<AuthorizationSessionDto> AuthorizationSessions { get; }
        public ICommand ReconnectRealtimeSessionCommand { get; }
        public ICommand SaveNotificationPreferencesCommand { get; }
        public ICommand OpenConnectedDevicesPageCommand { get; }
        public ICommand OpenIntegrationsSettingsCommand { get; }
        public ICommand OpenAccountAccessCommand { get; }
        public ICommand OpenToolsSettingsCommand { get; }
        public ICommand RetryRealtimeProvidersCommand { get; }
        public ICommand RefreshConnectedDevicesCommand { get; }
        public ICommand ToggleRevokedConnectedDevicesCommand { get; }
        public ICommand StartLocalAgentCommand { get; }
        public ICommand StopLocalAgentCommand { get; }
        public ICommand DisconnectConnectedDeviceCommand { get; }
        public ICommand RevokeConnectedDeviceCommand { get; }
        public ICommand RotateConnectedDeviceCredentialCommand { get; }
        public ICommand OpenConnectedDeviceEventsCommand { get; }
        public ICommand LoadMoreConnectedDeviceEventsCommand { get; }
        public ICommand SelectConnectedDevicesFleetTabCommand { get; }
        public ICommand OpenConnectedDeviceCommandsCommand { get; }
        public ICommand LoadMoreConnectedDeviceFleetEventsCommand { get; }
        public ICommand LoadMoreConnectedDeviceCommandsCommand { get; }
        public ICommand OpenConnectedDeviceEnrollmentCommand { get; }
        public ICommand CloseConnectedDeviceEnrollmentCommand { get; }
        public ICommand CreateConnectedDeviceEnrollmentCommand { get; }
        public ICommand CopyConnectedDeviceEnrollmentCodeCommand { get; }
        public ICommand CopyConnectedDeviceEnrollmentCommandCommand { get; }
        public ICommand CopyConnectedDeviceEnrollmentStartCommand { get; }
        public ICommand RevokeConnectedDeviceEnrollmentCommand { get; }
        public ICommand CopyConnectedDeviceRotationKeyCommand { get; }
        public ICommand CopyConnectedDeviceRotationImportCommand { get; }
        public ICommand SaveConnectedDeviceRuleCommand { get; }
        public ICommand NewConnectedDeviceRuleCommand { get; }
        public ICommand AddConnectedDeviceRuleEffectCommand { get; }
        public ICommand RemoveConnectedDeviceRuleEffectCommand { get; }
        public ICommand MoveConnectedDeviceRuleEffectUpCommand { get; }
        public ICommand MoveConnectedDeviceRuleEffectDownCommand { get; }
        public ICommand ClearConnectedDeviceRuleDeviceCommand { get; }
        public ICommand OpenConnectedDeviceMediaCommand { get; }
        public ICommand OpenConnectedDeviceConversationCommand { get; }
        public ICommand ApplyConnectedDeviceEventFiltersCommand { get; }
        public ICommand ApplyConnectedDeviceCommandFiltersCommand { get; }
        public ICommand ClearConnectedDeviceEventFiltersCommand { get; }
        public ICommand ClearConnectedDeviceCommandFiltersCommand { get; }
        public ICommand EditConnectedDeviceRuleCommand { get; }
        public ICommand ToggleConnectedDeviceRuleCommand { get; }
        public ICommand DeleteConnectedDeviceRuleCommand { get; }

        public ObservableCollection<ApiPrompt> Prompts
        {
            get => _prompts;
            set => SetProperty(ref _prompts, value);
        }

        public ObservableCollection<NotificationPreferenceRowViewModel> NotificationPreferenceRows
        {
            get => _notificationPreferenceRows;
            set => SetProperty(ref _notificationPreferenceRows, value);
        }

        public ObservableCollection<ConnectedDeviceViewModel> ConnectedDevices
        {
            get => _connectedDevices;
            set
            {
                if (!SetProperty(ref _connectedDevices, value))
                {
                    return;
                }

                DeviceBrowser.SetDevices(value.ToArray());
                OnPropertyChanged(nameof(ConnectedDeviceTotalCount));
                OnPropertyChanged(nameof(ConnectedDeviceOnlineCount));
                OnPropertyChanged(nameof(ConnectedDeviceOfflineCount));
                OnPropertyChanged(nameof(ConnectedDeviceComponentCount));
                OnPropertyChanged(nameof(ConnectedDeviceDegradedComponentCount));
                OnPropertyChanged(nameof(ConnectedDevicesOverview));
            }
        }

        public ObservableCollection<ConnectedDeviceEventRuleViewModel> ConnectedDeviceEventRules
        {
            get => _connectedDeviceEventRules;
            private set
            {
                if (!SetProperty(ref _connectedDeviceEventRules, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceEventRules));
                OnPropertyChanged(nameof(ConnectedDeviceRuleCount));
                OnPropertyChanged(nameof(ConnectedDevicesOverview));
            }
        }

        public bool HasConnectedDeviceEventRules => ConnectedDeviceEventRules.Count > 0;

        public ConnectedDeviceBrowserViewModel DeviceBrowser { get; } = new();

        public int ConnectedDeviceTotalCount => ConnectedDevices.Count;
        public int ConnectedDeviceOnlineCount => ConnectedDevices.Count(device => device.IsOnline);
        public int ConnectedDeviceOfflineCount => ConnectedDevices.Count(device => !device.IsOnline && !device.IsRevoked);
        public int ConnectedDeviceRuleCount => ConnectedDeviceEventRules.Count;
        public int ConnectedDeviceComponentCount => ConnectedDevices.Sum(device => device.Components.Count);
        public int ConnectedDeviceDegradedComponentCount => ConnectedDevices.Sum(device => device.DegradedComponentCount);
        public int ConnectedDeviceFailedCommandCount => _failedCommandSnapshotCount;
        public int ConnectedDeviceRecentCommandCount => ConnectedDeviceCommands.Count;

        public string SelectedConnectedDevicesFleetTab
        {
            get => _selectedConnectedDevicesFleetTab;
            private set
            {
                if (!SetProperty(ref _selectedConnectedDevicesFleetTab, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(IsConnectedDevicesOverviewTabSelected));
                OnPropertyChanged(nameof(IsConnectedDevicesDevicesTabSelected));
                OnPropertyChanged(nameof(IsConnectedDevicesLiveTabSelected));
                OnPropertyChanged(nameof(IsConnectedDevicesRulesTabSelected));
                OnPropertyChanged(nameof(IsConnectedDevicesEventsTabSelected));
                OnPropertyChanged(nameof(IsConnectedDevicesCommandsTabSelected));
            }
        }

        public bool IsConnectedDevicesOverviewTabSelected => string.Equals(SelectedConnectedDevicesFleetTab, OverviewTab, StringComparison.OrdinalIgnoreCase);
        public bool IsConnectedDevicesDevicesTabSelected => string.Equals(SelectedConnectedDevicesFleetTab, "devices", StringComparison.OrdinalIgnoreCase);
        public bool IsConnectedDevicesLiveTabSelected => string.Equals(SelectedConnectedDevicesFleetTab, "live", StringComparison.OrdinalIgnoreCase);
        public bool IsConnectedDevicesRulesTabSelected => string.Equals(SelectedConnectedDevicesFleetTab, "rules", StringComparison.OrdinalIgnoreCase);
        public bool IsConnectedDevicesEventsTabSelected => string.Equals(SelectedConnectedDevicesFleetTab, "events", StringComparison.OrdinalIgnoreCase);
        public bool IsConnectedDevicesCommandsTabSelected => string.Equals(SelectedConnectedDevicesFleetTab, CommandsTab, StringComparison.OrdinalIgnoreCase);

        public ObservableCollection<ConnectedDeviceEventViewModel> ConnectedDeviceEvents
        {
            get => _connectedDeviceEvents;
            private set
            {
                if (!SetProperty(ref _connectedDeviceEvents, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceEvents));
                OnPropertyChanged(nameof(HasNoConnectedDeviceEvents));
                OnPropertyChanged(nameof(ConnectedDeviceEventsDialogSummary));
            }
        }

        public bool HasConnectedDeviceEvents => ConnectedDeviceEvents.Count > 0;
        public bool HasNoConnectedDeviceEvents => ConnectedDeviceEvents.Count == 0 && !IsLoadingConnectedDeviceEvents;

        public ObservableCollection<ConnectedDeviceEventViewModel> ConnectedDeviceFleetEvents
        {
            get => _connectedDeviceFleetEvents;
            private set
            {
                if (!SetProperty(ref _connectedDeviceFleetEvents, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceFleetEvents));
                OnPropertyChanged(nameof(HasNoConnectedDeviceFleetEvents));
            }
        }

        public bool HasConnectedDeviceFleetEvents => ConnectedDeviceFleetEvents.Count > 0;
        public bool HasNoConnectedDeviceFleetEvents => ConnectedDeviceFleetEvents.Count == 0 && !IsLoadingConnectedDeviceFleetEvents;

        public ObservableCollection<ConnectedDeviceCommandHistoryItemViewModel> ConnectedDeviceCommands
        {
            get => _connectedDeviceCommands;
            private set
            {
                if (!SetProperty(ref _connectedDeviceCommands, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceCommands));
                OnPropertyChanged(nameof(HasNoConnectedDeviceCommands));
                OnPropertyChanged(nameof(ConnectedDeviceRecentCommandCount));
                OnPropertyChanged(nameof(ConnectedDeviceFailedCommandCount));
            }
        }

        public bool HasConnectedDeviceCommands => ConnectedDeviceCommands.Count > 0;
        public bool HasNoConnectedDeviceCommands => ConnectedDeviceCommands.Count == 0 && !IsLoadingConnectedDeviceCommands;

        public ConnectedDeviceViewModel? SelectedConnectedDeviceEventsDevice
        {
            get => _selectedConnectedDeviceEventsDevice;
            private set
            {
                if (!SetProperty(ref _selectedConnectedDeviceEventsDevice, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(ConnectedDeviceEventsDialogTitle));
            }
        }

        public string ConnectedDeviceEventsDialogTitle => SelectedConnectedDeviceEventsDevice == null
            ? "Device events"
            : $"{SelectedConnectedDeviceEventsDevice.Title} events";

        public string ConnectedDeviceEventsDialogSummary => ConnectedDeviceEvents.Count == 0
            ? "Latest events"
            : $"Latest {ConnectedDeviceEvents.Count} events";

        public bool IsConnectedDeviceEventsDialogOpen
        {
            get => _isConnectedDeviceEventsDialogOpen;
            set => SetProperty(ref _isConnectedDeviceEventsDialogOpen, value);
        }

        public bool IsLoadingConnectedDeviceEvents
        {
            get => _isLoadingConnectedDeviceEvents;
            private set
            {
                if (SetProperty(ref _isLoadingConnectedDeviceEvents, value))
                {
                    OnPropertyChanged(nameof(HasNoConnectedDeviceEvents));
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceEvents));
                }
            }
        }

        public bool IsLoadingMoreConnectedDeviceEvents
        {
            get => _isLoadingMoreConnectedDeviceEvents;
            private set
            {
                if (SetProperty(ref _isLoadingMoreConnectedDeviceEvents, value))
                {
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceEvents));
                }
            }
        }

        public bool HasMoreConnectedDeviceEvents
        {
            get => _hasMoreConnectedDeviceEvents;
            private set
            {
                if (SetProperty(ref _hasMoreConnectedDeviceEvents, value))
                {
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceEvents));
                }
            }
        }

        public bool CanLoadMoreConnectedDeviceEvents => HasMoreConnectedDeviceEvents && !IsLoadingConnectedDeviceEvents && !IsLoadingMoreConnectedDeviceEvents;

        public string ConnectedDeviceEventsStatusText
        {
            get => _connectedDeviceEventsStatusText;
            private set => SetProperty(ref _connectedDeviceEventsStatusText, value ?? string.Empty);
        }

        public bool IsLoadingConnectedDeviceFleetEvents
        {
            get => _isLoadingConnectedDeviceFleetEvents;
            private set
            {
                if (SetProperty(ref _isLoadingConnectedDeviceFleetEvents, value))
                {
                    OnPropertyChanged(nameof(HasNoConnectedDeviceFleetEvents));
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceFleetEvents));
                }
            }
        }

        public bool IsLoadingMoreConnectedDeviceFleetEvents
        {
            get => _isLoadingMoreConnectedDeviceFleetEvents;
            private set
            {
                if (SetProperty(ref _isLoadingMoreConnectedDeviceFleetEvents, value))
                {
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceFleetEvents));
                }
            }
        }

        public bool HasMoreConnectedDeviceFleetEvents
        {
            get => _hasMoreConnectedDeviceFleetEvents;
            private set
            {
                if (SetProperty(ref _hasMoreConnectedDeviceFleetEvents, value))
                {
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceFleetEvents));
                }
            }
        }

        public bool CanLoadMoreConnectedDeviceFleetEvents => HasMoreConnectedDeviceFleetEvents && !IsLoadingConnectedDeviceFleetEvents && !IsLoadingMoreConnectedDeviceFleetEvents;

        public string ConnectedDeviceFleetEventsStatusText
        {
            get => _connectedDeviceFleetEventsStatusText;
            private set => SetProperty(ref _connectedDeviceFleetEventsStatusText, value ?? string.Empty);
        }

        public bool IsLoadingConnectedDeviceCommands
        {
            get => _isLoadingConnectedDeviceCommands;
            private set
            {
                if (SetProperty(ref _isLoadingConnectedDeviceCommands, value))
                {
                    OnPropertyChanged(nameof(HasNoConnectedDeviceCommands));
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceCommands));
                }
            }
        }

        public bool IsLoadingMoreConnectedDeviceCommands
        {
            get => _isLoadingMoreConnectedDeviceCommands;
            private set
            {
                if (SetProperty(ref _isLoadingMoreConnectedDeviceCommands, value))
                {
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceCommands));
                }
            }
        }

        public bool HasMoreConnectedDeviceCommands
        {
            get => _hasMoreConnectedDeviceCommands;
            private set
            {
                if (SetProperty(ref _hasMoreConnectedDeviceCommands, value))
                {
                    OnPropertyChanged(nameof(CanLoadMoreConnectedDeviceCommands));
                }
            }
        }

        public bool CanLoadMoreConnectedDeviceCommands => HasMoreConnectedDeviceCommands && !IsLoadingConnectedDeviceCommands && !IsLoadingMoreConnectedDeviceCommands;

        public string ConnectedDeviceCommandsStatusText
        {
            get => _connectedDeviceCommandsStatusText;
            private set => SetProperty(ref _connectedDeviceCommandsStatusText, value ?? string.Empty);
        }

        public string ConnectedDeviceCommandsScopeText => _selectedConnectedDeviceCommandsDevice == null
            ? "Showing fleet command history."
            : $"Showing commands for {_selectedConnectedDeviceCommandsDevice.Title}.";

        public ObservableCollection<string> ConnectedDeviceRuleEventTypeOptions
        {
            get => _connectedDeviceRuleEventTypeOptions;
            private set => SetProperty(ref _connectedDeviceRuleEventTypeOptions, value);
        }

        public ObservableCollection<ConnectedDeviceRuleEffectFormViewModel> ConnectedDeviceRuleEffects
        {
            get => _connectedDeviceRuleEffects;
            private set => SetProperty(ref _connectedDeviceRuleEffects, value);
        }

        public ObservableCollection<string> ConnectedDeviceRuleActionOptions
        {
            get => _connectedDeviceRuleActionOptions;
            private set => SetProperty(ref _connectedDeviceRuleActionOptions, value);
        }

        public ObservableCollection<string> ConnectedDeviceRuleEffectTypeOptions { get; } = new(new[] { NotifyEffect, "post_message", "run_ai", "invoke_device_action", "realtime_media" });
        public ObservableCollection<string> ConnectedDeviceRuleEffectTargetOptions { get; } = new(new[] { "event_device", "device" });
        public ObservableCollection<string> ConnectedDeviceRulePermissionOptions { get; } = new(new[] { "read", "write", "shell", "gui" });

        public ObservableCollection<ConnectedDeviceRuntime> ConnectedDeviceRuntimes
        {
            get => _connectedDeviceRuntimes;
            private set
            {
                if (!SetProperty(ref _connectedDeviceRuntimes, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceRuntimes));
                OnPropertyChanged(nameof(UseFreeformConnectedDeviceEnrollmentRuntime));
            }
        }

        public bool HasConnectedDeviceRuntimes => ConnectedDeviceRuntimes.Count > 0;

        public bool UseFreeformConnectedDeviceEnrollmentRuntime => !HasConnectedDeviceRuntimes || IsCustomConnectedDeviceEnrollmentRuntime;

        public bool IsCustomConnectedDeviceEnrollmentRuntime
        {
            get => _isCustomConnectedDeviceEnrollmentRuntime;
            private set
            {
                if (!SetProperty(ref _isCustomConnectedDeviceEnrollmentRuntime, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(UseFreeformConnectedDeviceEnrollmentRuntime));
            }
        }

        public ObservableCollection<ConnectedDeviceEnrollment> ConnectedDeviceEnrollments
        {
            get => _connectedDeviceEnrollments;
            private set
            {
                if (!SetProperty(ref _connectedDeviceEnrollments, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceEnrollments));
            }
        }

        public bool HasConnectedDeviceEnrollments => ConnectedDeviceEnrollments.Count > 0;

        public ConnectedDeviceRuntime? SelectedConnectedDeviceRuntime
        {
            get => _selectedConnectedDeviceRuntime;
            set
            {
                if (!SetProperty(ref _selectedConnectedDeviceRuntime, value))
                {
                    return;
                }

                if (value != null)
                {
                    ConnectedDeviceEnrollmentTransports.Clear();
                    foreach (var transport in value.SupportedTransports is { Count: > 0 } ? value.SupportedTransports : new List<string> { value.Transport ?? "local_agent_websocket" })
                        ConnectedDeviceEnrollmentTransports.Add(transport);
                    ConnectedDeviceEnrollmentTransport = ConnectedDeviceEnrollmentTransports.FirstOrDefault() ?? "local_agent_websocket";
                    if (IsCustomLocalAgentRuntime(value))
                    {
                        IsCustomConnectedDeviceEnrollmentRuntime = true;
                        ConnectedDeviceEnrollmentRuntime = string.Empty;
                        ConnectedDeviceEnrollmentRuntimePlaceholder = "custom-device, gateway, my-lab-controller";
                        ConnectedDeviceEnrollmentDeviceNamePlaceholder = "Optional";
                        return;
                    }

                    IsCustomConnectedDeviceEnrollmentRuntime = false;
                    ConnectedDeviceEnrollmentRuntime = value.Name;
                    ApplyConnectedDeviceRuntimeDefaults(value);
                }
            }
        }

        public bool IsLoadingConnectedDevices
        {
            get => _isLoadingConnectedDevices;
            private set => SetProperty(ref _isLoadingConnectedDevices, value);
        }

        public string ConnectedDevicesStatusText
        {
            get => _connectedDevicesStatusText;
            private set => SetProperty(ref _connectedDevicesStatusText, value);
        }

        public bool ShowRevokedConnectedDevices
        {
            get => _showRevokedConnectedDevices;
            set
            {
                if (!SetProperty(ref _showRevokedConnectedDevices, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(RevokedConnectedDevicesToggleText));
                OnPropertyChanged(nameof(HiddenRevokedConnectedDeviceCount));
                ApplyConnectedDeviceDisplayFilter();
            }
        }

        public bool HasRevokedConnectedDevices => _revokedConnectedDeviceCount > 0;
        public int HiddenRevokedConnectedDeviceCount => ShowRevokedConnectedDevices ? 0 : _revokedConnectedDeviceCount;
        public string RevokedConnectedDevicesToggleText => ShowRevokedConnectedDevices ? "Hide revoked" : "Show revoked";

        public string LocalAgentProcessStatusText
        {
            get => _localAgentProcessStatusText;
            private set => SetProperty(ref _localAgentProcessStatusText, value);
        }

        public string LocalAgentLastIssueText
        {
            get => _localAgentLastIssueText;
            private set => SetProperty(ref _localAgentLastIssueText, value);
        }

        public bool HasLocalAgentLastIssue
        {
            get => _hasLocalAgentLastIssue;
            private set => SetProperty(ref _hasLocalAgentLastIssue, value);
        }

        public bool IsLocalAgentAvailable => _localAgentProcessService.IsAvailable;

        public bool IsLocalAgentRunning => _localAgentProcessService.IsRunning;

        public bool IsConnectedDeviceEnrollmentOpen
        {
            get => _isConnectedDeviceEnrollmentOpen;
            set => SetProperty(ref _isConnectedDeviceEnrollmentOpen, value);
        }

        public bool IsConnectedDeviceRuleDialogOpen
        {
            get => _isConnectedDeviceRuleDialogOpen;
            set => SetProperty(ref _isConnectedDeviceRuleDialogOpen, value);
        }

        public bool IsCreatingConnectedDeviceEnrollment
        {
            get => _isCreatingConnectedDeviceEnrollment;
            private set => SetProperty(ref _isCreatingConnectedDeviceEnrollment, value);
        }

        public bool HasConnectedDeviceEnrollmentResult
        {
            get => _hasConnectedDeviceEnrollmentResult;
            private set => SetProperty(ref _hasConnectedDeviceEnrollmentResult, value);
        }

        public bool HasConnectedDeviceRotationResult
        {
            get => _hasConnectedDeviceRotationResult;
            private set => SetProperty(ref _hasConnectedDeviceRotationResult, value);
        }

        public string ConnectedDeviceRotationKey
        {
            get => _connectedDeviceRotationKey;
            private set => SetProperty(ref _connectedDeviceRotationKey, value ?? string.Empty);
        }

        public string ConnectedDeviceRotationImportCommand
        {
            get => _connectedDeviceRotationImportCommand;
            private set => SetProperty(ref _connectedDeviceRotationImportCommand, value ?? string.Empty);
        }

        public string ConnectedDeviceRotationStatusText
        {
            get => _connectedDeviceRotationStatusText;
            private set => SetProperty(ref _connectedDeviceRotationStatusText, value ?? string.Empty);
        }

        public string ConnectedDeviceRuleStatusText
        {
            get => _connectedDeviceRuleStatusText;
            private set
            {
                if (!SetProperty(ref _connectedDeviceRuleStatusText, value ?? string.Empty))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasConnectedDeviceRuleStatusText));
            }
        }

        public bool HasConnectedDeviceRuleStatusText => !string.IsNullOrWhiteSpace(ConnectedDeviceRuleStatusText);

        public string ConnectedDeviceRuleName
        {
            get => _connectedDeviceRuleName;
            set => SetProperty(ref _connectedDeviceRuleName, value ?? string.Empty);
        }

        public string ConnectedDeviceRuleEventType
        {
            get => _connectedDeviceRuleEventType;
            set => SetProperty(ref _connectedDeviceRuleEventType, value ?? string.Empty);
        }

        public ConnectedDeviceRuleEffectFormViewModel? SelectedConnectedDeviceRuleEffect
        {
            get => _selectedConnectedDeviceRuleEffect;
            set
            {
                if (!SetProperty(ref _selectedConnectedDeviceRuleEffect, value))
                {
                    return;
                }

                RefreshConnectedDeviceRuleActionOptions();
            }
        }

        public string NewConnectedDeviceRuleEffectType
        {
            get => _newConnectedDeviceRuleEffectType;
            set => SetProperty(ref _newConnectedDeviceRuleEffectType, value ?? NotifyEffect);
        }

        public int ConnectedDeviceRuleCooldownSeconds
        {
            get => _connectedDeviceRuleCooldownSeconds;
            set => SetProperty(ref _connectedDeviceRuleCooldownSeconds, Math.Clamp(value, 0, 86_400));
        }

        public int ConnectedDeviceRuleFailureBackoffSeconds
        {
            get => _connectedDeviceRuleFailureBackoffSeconds;
            set => SetProperty(ref _connectedDeviceRuleFailureBackoffSeconds, Math.Clamp(value, 0, 86_400));
        }

        public int ConnectedDeviceRuleHourlyAttemptLimit
        {
            get => _connectedDeviceRuleHourlyAttemptLimit;
            set => SetProperty(ref _connectedDeviceRuleHourlyAttemptLimit, Math.Clamp(value, 1, 10_000));
        }

        public bool ConnectedDeviceRuleEnabled
        {
            get => _connectedDeviceRuleEnabled;
            set => SetProperty(ref _connectedDeviceRuleEnabled, value);
        }

        public ConnectedDeviceViewModel? SelectedConnectedDeviceRuleDevice
        {
            get => _selectedConnectedDeviceRuleDevice;
            set
            {
                if (!SetProperty(ref _selectedConnectedDeviceRuleDevice, value))
                {
                    return;
                }

                if (value != null) _originalRuleTriggerDeviceId = value.Id;

                RefreshConnectedDeviceRuleEventTypeOptions();
                RefreshConnectedDeviceRuleActionOptions();
            }
        }

        public string ConnectedDeviceEnrollmentLabel
        {
            get => _connectedDeviceEnrollmentLabel;
            set => SetProperty(ref _connectedDeviceEnrollmentLabel, value ?? string.Empty);
        }

        public string ConnectedDeviceEnrollmentDeviceKind
        {
            get => _connectedDeviceEnrollmentDeviceKind;
            set => SetProperty(ref _connectedDeviceEnrollmentDeviceKind, value ?? string.Empty);
        }

        public string ConnectedDeviceEnrollmentRuntime
        {
            get => _connectedDeviceEnrollmentRuntime;
            set
            {
                if (!SetProperty(ref _connectedDeviceEnrollmentRuntime, value ?? string.Empty))
                {
                    return;
                }

                ConnectedDeviceEnrollmentCommand = string.Empty;
                ConnectedDeviceEnrollmentStartCommand = string.IsNullOrWhiteSpace(_connectedDeviceEnrollmentRuntime)
                    ? string.Empty
                    : $"yarn device:start --runtime {_connectedDeviceEnrollmentRuntime.Trim()}";
            }
        }

        public string ConnectedDeviceEnrollmentDeviceName
        {
            get => _connectedDeviceEnrollmentDeviceName;
            set => SetProperty(ref _connectedDeviceEnrollmentDeviceName, value ?? string.Empty);
        }

        public int ConnectedDeviceEnrollmentExpiresInMinutes
        {
            get => _connectedDeviceEnrollmentExpiresInMinutes;
            set => SetProperty(ref _connectedDeviceEnrollmentExpiresInMinutes, Math.Clamp(value, 1, 60));
        }

        public string ConnectedDeviceEnrollmentCode
        {
            get => _connectedDeviceEnrollmentCode;
            private set => SetProperty(ref _connectedDeviceEnrollmentCode, value);
        }

        public string ConnectedDeviceEnrollmentCommand
        {
            get => _connectedDeviceEnrollmentCommand;
            private set => SetProperty(ref _connectedDeviceEnrollmentCommand, value);
        }

        public string ConnectedDeviceEnrollmentStartCommand
        {
            get => _connectedDeviceEnrollmentStartCommand;
            private set => SetProperty(ref _connectedDeviceEnrollmentStartCommand, value);
        }

        public string ConnectedDeviceEnrollmentStatusText
        {
            get => _connectedDeviceEnrollmentStatusText;
            private set => SetProperty(ref _connectedDeviceEnrollmentStatusText, value);
        }

        public string ConnectedDeviceEnrollmentRuntimePlaceholder
        {
            get => _connectedDeviceEnrollmentRuntimePlaceholder;
            private set => SetProperty(ref _connectedDeviceEnrollmentRuntimePlaceholder, value);
        }

        public string ConnectedDeviceEnrollmentDeviceNamePlaceholder
        {
            get => _connectedDeviceEnrollmentDeviceNamePlaceholder;
            private set => SetProperty(ref _connectedDeviceEnrollmentDeviceNamePlaceholder, value);
        }

        public string SessionConnectionStatusText
        {
            get => _sessionConnectionStatusText;
            private set => SetProperty(ref _sessionConnectionStatusText, value);
        }

        public ObservableCollection<string> Models
        {
            get => _models;
            set => SetProperty(ref _models, value);
        }

        public ObservableCollection<string> ImageModels
        {
            get => _imageModels;
            set => SetProperty(ref _imageModels, value);
        }

        public ObservableCollection<string> VoiceNames
        {
            get => _voiceNames;
            set => SetProperty(ref _voiceNames, value);
        }

        public ObservableCollection<string> SpeechModels
        {
            get => _speechModels;
            set => SetProperty(ref _speechModels, value);
        }

        public ObservableCollection<string> SpeechProviders
        {
            get => _speechProviders;
            set => SetProperty(ref _speechProviders, value);
        }

        public ObservableCollection<RealtimeProviderInfoDto> RealtimeProviders
        {
            get => _realtimeProviders;
            set
            {
                if (SetProperty(ref _realtimeProviders, value))
                {
                    OnPropertyChanged(nameof(AreRealtimeProviderControlsEnabled));
                }
            }
        }

        public ObservableCollection<RealtimeVoiceInfoDto> RealtimeVoices
        {
            get => _realtimeVoices;
            set => SetProperty(ref _realtimeVoices, value);
        }

        public RealtimeProviderInfoDto? SelectedRealtimeProvider
        {
            get => _selectedRealtimeProvider;
            set
            {
                if (!SetProperty(ref _selectedRealtimeProvider, value))
                {
                    return;
                }

                if (value == null)
                {
                    OnPropertyChanged(nameof(AvailableVoiceModels));
                    SelectedVoiceModel = null;
                    RealtimeVoices = new ObservableCollection<RealtimeVoiceInfoDto>();
                    SelectedRealtimeVoice = null;
                    return;
                }

                if (!IsLoadingRealtimeProviders)
                    _userSettingsService.Set(UserSettings.RealtimeProvider, value.Name);

                SetVoiceDefaults(value, null, null);
            }
        }

        public List<VoiceModelDto> AvailableVoiceModels =>
            _voiceModels.Where(model => string.Equals(model.Provider, SelectedRealtimeProvider?.Name, StringComparison.OrdinalIgnoreCase)).ToList();

        public VoiceModelDto? SelectedVoiceModel
        {
            get => _selectedVoiceModel;
            set
            {
                // Rebinding the model picker briefly clears its selection.
                if (value == null && SelectedRealtimeProvider != null && AvailableVoiceModels.Count > 0)
                    return;

                if (!SetProperty(ref _selectedVoiceModel, value) || value == null)
                    return;

                if (!IsLoadingRealtimeProviders)
                {
                    if (_userSettingsService.Get<string>(UserSettings.RealtimeProvider) != value.Provider)
                        _userSettingsService.Set(UserSettings.RealtimeProvider, value.Provider);

                    _userSettingsService.Set(UserSettings.RealtimeModel, value.Id);
                }

                RealtimeVoices = new(value.Voices);
                SelectedRealtimeVoice = value.Voices.FirstOrDefault(voice => voice.Id == value.DefaultVoice) ?? value.Voices.FirstOrDefault();
                OnPropertyChanged(nameof(SelectedRealtimeModel));
            }
        }

        private void SetVoiceDefaults(RealtimeProviderInfoDto provider, string? savedModel, string? savedVoice)
        {
            OnPropertyChanged(nameof(AvailableVoiceModels));
            SelectedVoiceModel = RealtimeProviderSelection.SelectModel(_voiceModels, provider, savedModel);

            if (SelectedVoiceModel == null || (!SelectedVoiceModel.IsLive && SelectedVoiceModel.Voices.Count == 0))
            {
                RealtimeVoices = new(provider.Voices);
                SelectedRealtimeVoice = RealtimeProviderSelection.SelectVoice(provider, savedVoice);
                OnPropertyChanged(nameof(SelectedRealtimeModel));
                return;
            }

            SelectedRealtimeVoice = RealtimeVoices.FirstOrDefault(voice => voice.Id == savedVoice) ?? SelectedRealtimeVoice;
        }

        public RealtimeVoiceInfoDto? SelectedRealtimeVoice
        {
            get => _selectedRealtimeVoice;
            set
            {
                if (!SetProperty(ref _selectedRealtimeVoice, value) || value == null)
                {
                    return;
                }

                if (!IsLoadingRealtimeProviders)
                    _userSettingsService.Set(UserSettings.RealtimeVoice, value.Id);
            }
        }

        public string SelectedRealtimeModel => SelectedVoiceModel?.ProviderModel ?? SelectedRealtimeProvider?.DefaultModel ?? string.Empty;

        public bool IsStreamingEnabled
        {
            get => _userSettingsService.Get<bool>(UserSettings.StreamReply);
            set => _userSettingsService.Set(UserSettings.StreamReply, value);
        }

        public bool ShowIntermediateMessages
        {
            get => _userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages);
            set => _userSettingsService.Set(UserSettings.ShowIntermediateMessages, value);
        }

        public bool ShowRunStatusAndDuration
        {
            get => _userSettingsService.Get(UserSettings.ShowRunStatusAndDuration, true);
            set => _userSettingsService.Set(UserSettings.ShowRunStatusAndDuration, value);
        }

        // Keeping your current behavior exactly (same setting key) to avoid breaking anything.
        public bool IsContinuous
        {
            get => _userSettingsService.Get<bool>(UserSettings.StreamReply);
            set => _userSettingsService.Set(UserSettings.StreamReply, value);
        }

        public bool IsSpeechToTextEnabled
        {
            get => _userSettingsService.Get<bool>(UserSettings.SpeechToTextEnabled);
            set => _userSettingsService.Set(UserSettings.SpeechToTextEnabled, value);
        }

        public bool ToolsEnabled
        {
            get => _userSettingsService.Get<bool>(UserSettings.ToolsEnabled);
            set => _userSettingsService.Set(UserSettings.ToolsEnabled, value);
        }

        public string ToolSelectionSummary
        {
            get
            {
                var count = (_userSettingsService.Get<string>(UserSettings.SelectedTools) ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
                return count switch
                {
                    0 => "No functions selected",
                    1 => "1 function selected",
                    _ => $"{count} functions selected",
                };
            }
        }

        public string IntegrationSummary
        {
            get => _integrationSummary;
            private set => SetProperty(ref _integrationSummary, value);
        }

        public bool IsLoadingRealtimeProviders
        {
            get => _isLoadingRealtimeProviders;
            private set
            {
                if (SetProperty(ref _isLoadingRealtimeProviders, value))
                {
                    OnPropertyChanged(nameof(AreRealtimeProviderControlsEnabled));
                    OnPropertyChanged(nameof(HasRealtimeProviderStatus));
                    OnPropertyChanged(nameof(CanRetryRealtimeProviders));
                }
            }
        }

        public string RealtimeProviderStatusMessage
        {
            get => _realtimeProviderStatusMessage;
            private set
            {
                if (SetProperty(ref _realtimeProviderStatusMessage, value))
                {
                    OnPropertyChanged(nameof(HasRealtimeProviderStatus));
                }
            }
        }

        public bool HasRealtimeProviderStatus => !string.IsNullOrWhiteSpace(RealtimeProviderStatusMessage);

        public bool AreRealtimeProviderControlsEnabled => !IsLoadingRealtimeProviders && RealtimeProviders.Count > 0;

        public bool CanRetryRealtimeProviders => !IsLoadingRealtimeProviders;

        public string CurrentUserName
        {
            get => _currentUserName;
            private set => SetProperty(ref _currentUserName, value);
        }

        public string CurrentUserEmail
        {
            get => _currentUserEmail;
            private set => SetProperty(ref _currentUserEmail, value);
        }

        public string CurrentUserStatusText
        {
            get => _currentUserStatusText;
            private set => SetProperty(ref _currentUserStatusText, value);
        }

        public ObservableCollection<AccountEmailChangeEligibleEmailDto> EligibleAccountEmails { get; } = new();

        public AccountEmailChangeEligibleEmailDto? SelectedAccountEmailCandidate
        {
            get => _selectedAccountEmailCandidate;
            set => SetProperty(ref _selectedAccountEmailCandidate, value);
        }

        public string AccountEmailChangeStatusText
        {
            get => _accountEmailChangeStatusText;
            private set => SetProperty(ref _accountEmailChangeStatusText, value);
        }

        public bool HasEligibleAccountEmails
        {
            get => _hasEligibleAccountEmails;
            private set
            {
                if (SetProperty(ref _hasEligibleAccountEmails, value))
                {
                    OnPropertyChanged(nameof(CanRequestAccountEmailChange));
                }
            }
        }

        public bool HasPendingAccountEmailChange
        {
            get => _hasPendingAccountEmailChange;
            private set => SetProperty(ref _hasPendingAccountEmailChange, value);
        }

        public bool IsAccountEmailChangeAvailable
        {
            get => _isAccountEmailChangeAvailable;
            private set
            {
                if (SetProperty(ref _isAccountEmailChangeAvailable, value))
                {
                    OnPropertyChanged(nameof(CanRequestAccountEmailChange));
                }
            }
        }

        public bool IsAccountEmailChangeLoading
        {
            get => _isAccountEmailChangeLoading;
            private set
            {
                if (SetProperty(ref _isAccountEmailChangeLoading, value))
                {
                    OnPropertyChanged(nameof(CanRequestAccountEmailChange));
                }
            }
        }

        public bool CanRequestAccountEmailChange => !IsAccountEmailChangeLoading && IsAccountEmailChangeAvailable && HasEligibleAccountEmails;

        public bool IsAccountEmailChangeBusy
        {
            get => _isAccountEmailChangeBusy;
            private set => SetProperty(ref _isAccountEmailChangeBusy, value);
        }

        public string LocalAgentAccessMode
        {
            get => _userSettingsService.Get<string>(UserSettings.LocalAgentAccessMode) ?? "UserProfile";
            set
            {
                _userSettingsService.Set(UserSettings.LocalAgentAccessMode, value);
                OnPropertyChanged(nameof(IsLocalAgentSelectedFolderMode));
                OnPropertyChanged();
            }
        }

        public bool IsLocalAgentSelectedFolderMode => string.Equals(LocalAgentAccessMode, "SelectedFolder", StringComparison.OrdinalIgnoreCase);

        public string LocalAgentSelectedRoot
        {
            get => _userSettingsService.Get<string>(UserSettings.LocalAgentSelectedRoot) ?? string.Empty;
            set
            {
                _userSettingsService.Set(UserSettings.LocalAgentSelectedRoot, value ?? string.Empty);
                OnPropertyChanged();
            }
        }

        public bool LocalAgentAllowRead
        {
            get => _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowRead);
            set => _userSettingsService.Set(UserSettings.LocalAgentAllowRead, value);
        }

        public bool LocalAgentAllowWrite
        {
            get => _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowWrite);
            set => _userSettingsService.Set(UserSettings.LocalAgentAllowWrite, value);
        }

        public bool LocalAgentAllowShell
        {
            get => _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowShell);
            set => _userSettingsService.Set(UserSettings.LocalAgentAllowShell, value);
        }

        public bool LocalAgentAllowGui
        {
            get => _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowGui);
            set => _userSettingsService.Set(UserSettings.LocalAgentAllowGui, value);
        }

        public bool LocalAgentStartAtWindowsLogin
        {
            get => _userSettingsService.Get<bool>(UserSettings.LocalAgentStartAtWindowsLogin);
            set
            {
                var previous = _userSettingsService.Get<bool>(UserSettings.LocalAgentStartAtWindowsLogin);
                if (previous == value)
                {
                    return;
                }

                _userSettingsService.Set(UserSettings.LocalAgentStartAtWindowsLogin, value);
                OnPropertyChanged();

                if (!_isApplyingLocalAgentStartupTaskSetting)
                {
                    _ = SafeRunAsync(() => ApplyLocalAgentStartupTaskSettingAsync(value, previous), "ApplyLocalAgentStartupTaskSettingAsync");
                }
            }
        }

        public string SelectedModel
        {
            get => _userSettingsService.Get<string>(UserSettings.ChatModel) ?? Gaia.Sdk.Contracts.Resources.ModelConstants.DefaultChatModel;
            set => _userSettingsService.Set(UserSettings.ChatModel, value);
        }

        public string SelectedImageModel
        {
            get => _userSettingsService.Get<string>(UserSettings.ImageModel) ?? string.Empty;
            set => _userSettingsService.Set(UserSettings.ImageModel, value);
        }

        public string SelectedSpeechModel
        {
            get
            {
                var selected = _userSettingsService.Get<string?>(UserSettings.TtsModelKey(SelectedSpeechProvider), null);
                return !string.IsNullOrEmpty(selected) && SpeechModels.Contains(selected) ? selected : DefaultProviderLabel;
            }
            set
            {
                if (value == null || !SpeechModels.Contains(value)) return;
                _userSettingsService.Set(UserSettings.TtsModelKey(SelectedSpeechProvider), value == DefaultProviderLabel ? string.Empty : value);
                OnPropertyChanged();
            }
        }

        public string SelectedVoiceName
        {
            get => _userSettingsService.Get<string>(UserSettings.VoiceName) ?? string.Empty;
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                    return;

                _userSettingsService.Set(UserSettings.VoiceName, value);
                OnPropertyChanged();
            }
        }

        public string SelectedSpeechProvider
        {
            get => _userSettingsService.Get<string>(UserSettings.SpeechProvider) ?? "openai";
            set
            {
                var current = _userSettingsService.Get<string>(UserSettings.SpeechProvider);
                _userSettingsService.Set(UserSettings.SpeechProvider, value);
                OnPropertyChanged();

                // Keep exact functionality: when speech provider changes, reload voices.
                // Also prevents redundant reloads when value doesn't change.
                if (!string.Equals(current, value, StringComparison.OrdinalIgnoreCase))
                    _ = SafeRunAsync(LoadVoicesAsync, "LoadVoicesAsync (SelectedSpeechProvider setter)");
            }
        }

        public int MaxTokens
        {
            get => _userSettingsService.Get<int>(UserSettings.MaxTokens);
            set => _userSettingsService.Set(UserSettings.MaxTokens, value);
        }

        public double Temperature
        {
            get => _userSettingsService.Get<double>(UserSettings.Temperature);
            set => _userSettingsService.Set(UserSettings.Temperature, value);
        }

        public double TopP
        {
            get => _userSettingsService.Get<double>(UserSettings.TopP);
            set => _userSettingsService.Set(UserSettings.TopP, value);
        }

        public double FrequencyPenalty
        {
            get => _userSettingsService.Get<double>(UserSettings.FrequencyPenalty);
            set => _userSettingsService.Set(UserSettings.FrequencyPenalty, value);
        }

        public double PresencePenalty
        {
            get => _userSettingsService.Get<double>(UserSettings.PresencePenalty);
            set => _userSettingsService.Set(UserSettings.PresencePenalty, value);
        }

        public string ReasoningEffort
        {
            get => _userSettingsService.Get<string>(UserSettings.ReasoningEffort) ?? "medium";
            set => _userSettingsService.Set(UserSettings.ReasoningEffort, value);
        }

        public IReadOnlyList<string> ReasoningEffortOptions { get; } = ["none", "low", "medium", "high"];

        public bool OverrideMaxTokens
        {
            get => _userSettingsService.Get<bool>(UserSettings.OverrideMaxTokens);
            set => SetOverride(UserSettings.OverrideMaxTokens, value, nameof(OverrideMaxTokens));
        }

        public bool OverrideTemperature
        {
            get => _userSettingsService.Get<bool>(UserSettings.OverrideTemperature);
            set => SetOverride(UserSettings.OverrideTemperature, value, nameof(OverrideTemperature));
        }

        public bool OverrideTopP
        {
            get => _userSettingsService.Get<bool>(UserSettings.OverrideTopP);
            set => SetOverride(UserSettings.OverrideTopP, value, nameof(OverrideTopP));
        }

        public bool OverrideFrequencyPenalty
        {
            get => _userSettingsService.Get<bool>(UserSettings.OverrideFrequencyPenalty);
            set => SetOverride(UserSettings.OverrideFrequencyPenalty, value, nameof(OverrideFrequencyPenalty));
        }

        public bool OverridePresencePenalty
        {
            get => _userSettingsService.Get<bool>(UserSettings.OverridePresencePenalty);
            set => SetOverride(UserSettings.OverridePresencePenalty, value, nameof(OverridePresencePenalty));
        }

        public bool OverrideReasoningEffort
        {
            get => _userSettingsService.Get<bool>(UserSettings.OverrideReasoningEffort);
            set => SetOverride(UserSettings.OverrideReasoningEffort, value, nameof(OverrideReasoningEffort));
        }

        public int ModelOverrideCount =>
            (OverrideMaxTokens ? 1 : 0)
            + (OverrideTemperature ? 1 : 0)
            + (OverrideTopP ? 1 : 0)
            + (OverrideFrequencyPenalty ? 1 : 0)
            + (OverridePresencePenalty ? 1 : 0)
            + (OverrideReasoningEffort ? 1 : 0);

        public string ModelOverrideSummary => ModelOverrideCount switch
        {
            0 => "Using GAIA and model defaults",
            1 => "1 custom value is sent with each new Run",
            var count => $"{count} custom values are sent with each new Run",
        };

        private void SetOverride(string settingKey, bool value, string propertyName)
        {
            if (_userSettingsService.Get<bool>(settingKey) == value)
            {
                return;
            }

            _userSettingsService.Set(settingKey, value);
            OnPropertyChanged(propertyName);
            OnPropertyChanged(nameof(ModelOverrideCount));
            OnPropertyChanged(nameof(ModelOverrideSummary));
        }

        public string? DefaultPromptId
        {
            get => _defaultPromptResolver.ConfiguredPromptId;
        }

        public string? PromptTitle
        {
            get => _promptTitle;
            set
            {
                if (value?.Length == 0)
                {
                    if (SetProperty(ref _promptTitle, null))
                    {
                        OnPropertyChanged(nameof(DefaultPromptSummary));
                    }
                    return;
                }

                if (SetProperty(ref _promptTitle, value))
                {
                    OnPropertyChanged(nameof(DefaultPromptSummary));
                }
            }
        }

        public int DefaultPromptVariableCount
        {
            get => _defaultPromptVariableCount;
            private set
            {
                if (SetProperty(ref _defaultPromptVariableCount, value))
                    OnPropertyChanged(nameof(DefaultPromptSummary));
            }
        }

        public bool DefaultPromptNeedsValues
        {
            get => _defaultPromptNeedsValues;
            private set
            {
                if (SetProperty(ref _defaultPromptNeedsValues, value))
                    OnPropertyChanged(nameof(DefaultPromptSummary));
            }
        }

        public string DefaultPromptSummary
        {
            get
            {
                if (string.IsNullOrWhiteSpace(PromptTitle))
                    return "No default instructions selected";
                if (DefaultPromptNeedsValues)
                    return $"“{PromptTitle}” needs variable values";
                return DefaultPromptVariableCount switch
                {
                    0 => $"Using “{PromptTitle}”",
                    1 => $"Using “{PromptTitle}” · 1 variable configured",
                    _ => $"Using “{PromptTitle}” · {DefaultPromptVariableCount} variables configured",
                };
            }
        }

        public bool IsFlyoutOpen
        {
            get => _isFlyoutOpen;
            set => SetProperty(ref _isFlyoutOpen, value);
        }

        public IReadOnlyDictionary<string, string> GetDefaultPromptVariables() =>
            _defaultPromptResolver.GetConfiguredVariables();

        public void SetDefaultPrompt(ApiPrompt prompt, IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(prompt);
            ArgumentNullException.ThrowIfNull(variables);

            var renderResult = PromptTemplate.Render(prompt.Content, variables);
            if (!renderResult.IsComplete)
                throw new InvalidOperationException("Every default-prompt variable must have a value.");

            var requiredVariables = PromptTemplate.ExtractVariables(prompt.Content);
            var savedValues = requiredVariables.ToDictionary(
                name => name,
                name => variables[name],
                StringComparer.Ordinal);

            _defaultPromptResolver.SaveConfiguration(prompt.Id, savedValues);
            PromptTitle = prompt.Name;
            DefaultPromptVariableCount = requiredVariables.Count;
            DefaultPromptNeedsValues = false;
            OnPropertyChanged(nameof(DefaultPromptId));
        }

        public void ClearDefaultPrompt()
        {
            _defaultPromptResolver.ClearConfiguration();
            PromptTitle = null;
            DefaultPromptVariableCount = 0;
            DefaultPromptNeedsValues = false;
            OnPropertyChanged(nameof(DefaultPromptId));
        }

        private async Task Logout()
        {
            ClearCurrentUser();
            await _authService.LogoutAsync();
            _eventAggregator.PublishLogoutRequested(new LogoutRequestedEvent());
        }

        private async Task ReconnectRealtimeSessionAsync()
        {
            try
            {
                await _userSessionService.ReconnectAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to reconnect realtime session");
                _appNotificationService?.Display($"Failed to reconnect realtime session: {ex.Message}");
            }
        }

        private static string MapConnectionState(UserSessionConnectionState state)
        {
            return state switch
            {
                UserSessionConnectionState.Open => "Connected",
                UserSessionConnectionState.Connecting => "Connecting",
                _ => "Disconnected",
            };
        }

        public async Task LoadAuthorizationSessionsAsync()
        {
            try
            {
                var sessions = await _authService.ListAuthorizationSessionsAsync();
                AuthorizationSessions.Clear();
                foreach (var session in sessions) AuthorizationSessions.Add(session);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load authorization sessions");
                _appNotificationService?.Display("Failed to load signed-in devices.");
            }
        }

        public async Task LoadCurrentUserAsync()
        {
            CurrentUserStatusText = "Loading account...";

            try
            {
                var user = await _authService.GetCurrentUserAsync();
                CurrentUserName = NormalizeIdentityValue(user.Name, MissingNameLabel);
                CurrentUserEmail = NormalizeIdentityValue(user.Email, MissingEmailLabel);
                CurrentUserStatusText = "Canonical GAIA account";
                await LoadAccountEmailChangeStatusAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load current GAIA account");
                CurrentUserName = MissingNameLabel;
                CurrentUserEmail = MissingEmailLabel;
                CurrentUserStatusText = "Account identity is temporarily unavailable";
            }
        }

        private async Task LoadAccountEmailChangeStatusAsync()
        {
            IsAccountEmailChangeLoading = true;
            IsAccountEmailChangeAvailable = false;
            AccountEmailChangeStatusText = "Checking account email options...";

            try
            {
                var status = await _authService.GetAccountEmailChangeStatusAsync();
                ApplyAccountEmailChangeStatus(status);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load account email change status");
                AccountEmailChangeStatusText = "Account email options are temporarily unavailable.";
            }
            finally
            {
                IsAccountEmailChangeLoading = false;
            }
        }

        private async Task RequestAccountEmailChangeAsync()
        {
            if (!IsAccountEmailChangeAvailable)
            {
                AccountEmailChangeStatusText = EmailDeliveryUnavailableMessage;
                return;
            }

            if (SelectedAccountEmailCandidate is null)
            {
                AccountEmailChangeStatusText = "Link and verify another email-based sign-in method first.";
                return;
            }

            IsAccountEmailChangeBusy = true;
            try
            {
                ApplyAccountEmailChangeStatus(await _authService.RequestAccountEmailChangeAsync(SelectedAccountEmailCandidate.Email));
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to request account email change");
                AccountEmailChangeStatusText = ex.Message.Contains("assurance", StringComparison.OrdinalIgnoreCase)
                    ? "A recent sign-in is required. Sign in to GAIA again, then retry."
                    : "The email change could not be requested.";
            }
            finally
            {
                IsAccountEmailChangeBusy = false;
            }
        }

        private async Task ReauthenticateForAccountEmailChangeAsync()
        {
            if (!IsAccountEmailChangeAvailable)
            {
                AccountEmailChangeStatusText = EmailDeliveryUnavailableMessage;
                return;
            }

            IsAccountEmailChangeBusy = true;
            try
            {
                await _authService.SignInAsync();
                AccountEmailChangeStatusText = "Sign-in verified. Submit the new email when ready.";
                await LoadCurrentUserAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to reauthenticate for account email change");
                AccountEmailChangeStatusText = "Sign-in verification was cancelled or failed.";
            }
            finally
            {
                IsAccountEmailChangeBusy = false;
            }
        }

        private async Task ResendAccountEmailChangeAsync()
        {
            if (!IsAccountEmailChangeAvailable)
            {
                AccountEmailChangeStatusText = EmailDeliveryUnavailableMessage;
                return;
            }

            IsAccountEmailChangeBusy = true;
            try { ApplyAccountEmailChangeStatus(await _authService.ResendAccountEmailChangeAsync()); }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to resend account email confirmation");
                AccountEmailChangeStatusText = "The confirmation email could not be resent yet.";
            }
            finally { IsAccountEmailChangeBusy = false; }
        }

        private async Task CancelAccountEmailChangeAsync()
        {
            IsAccountEmailChangeBusy = true;
            try
            {
                await _authService.CancelAccountEmailChangeAsync();
                HasPendingAccountEmailChange = false;
                AccountEmailChangeStatusText = "No email change is pending.";
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to cancel account email change");
                AccountEmailChangeStatusText = "The pending email change could not be cancelled.";
            }
            finally { IsAccountEmailChangeBusy = false; }
        }

        private void ApplyAccountEmailChangeStatus(Gaia.Sdk.Contracts.Dto.Users.AccountEmailChangeStatusDto status)
        {
            var selectedEmail = SelectedAccountEmailCandidate?.Email;
            EligibleAccountEmails.Clear();
            foreach (var candidate in status.EligibleEmails)
            {
                EligibleAccountEmails.Add(candidate);
            }
            SelectedAccountEmailCandidate = EligibleAccountEmails.FirstOrDefault(candidate => candidate.Email == selectedEmail)
                ?? EligibleAccountEmails.FirstOrDefault();
            HasEligibleAccountEmails = EligibleAccountEmails.Count > 0;
            HasPendingAccountEmailChange = status.IsPending;
            IsAccountEmailChangeAvailable = status.IsAvailable;
            if (!status.IsAvailable)
                AccountEmailChangeStatusText = EmailDeliveryUnavailableMessage;
            else if (status.IsPending)
                AccountEmailChangeStatusText = $"Waiting for confirmation from {status.Email ?? "the new address"}. The current email remains active until confirmation.";
            else if (EligibleAccountEmails.Count == 0)
                AccountEmailChangeStatusText = "Link and verify another email-based sign-in method before changing the account email.";
            else
                AccountEmailChangeStatusText = "Choose a verified linked email for the canonical GAIA account.";
        }

        public async Task RevokeAuthorizationSessionAsync(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId)) return;
            await _authService.RevokeAuthorizationSessionAsync(sessionId);
            await LoadAuthorizationSessionsAsync();
        }

        private async Task RevokeOtherAuthorizationSessionsAsync()
        {
            await ConfirmSessionSignOutAsync(includeCurrent: false);
        }

        private Task RevokeAllAuthorizationSessionsAsync() => ConfirmSessionSignOutAsync(includeCurrent: true);

        private async Task ConfirmSessionSignOutAsync(bool includeCurrent)
        {
            var title = includeCurrent ? "Sign out everywhere" : "Sign out all other sessions";
            if (_dialogService is null) { _appNotificationService?.Display("Sign-out confirmation is unavailable."); return; }
            int count;
            try
            {
                var sessions = await _authService.ListAuthorizationSessionsAsync();
                count = sessions.Count(session => includeCurrent || !session.Current);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Could not count signed-in sessions");
                _appNotificationService?.Display("Could not load signed-in sessions. Try again.");
                return;
            }
            if (!includeCurrent && count == 0)
            {
                _appNotificationService?.Display("You have no other signed-in sessions.");
                return;
            }
            var scope = count == 1 ? "1 listed session" : $"{count} listed sessions";
            var message = includeCurrent
                ? $"Sign out all sessions, including this one? You currently have {scope}."
                : $"Sign out all other sessions ({scope})? You’ll stay signed in here.";
            var confirmed = await _dialogService.ShowDeleteDialogAsync(new GaiaDesktop.Shared.Models.Dialogs.DeleteConfirmationRequest(
                title, message, "Sign out", async () =>
                {
                    if (includeCurrent) await _authService.RevokeAllAuthorizationSessionsAsync();
                    else await _authService.RevokeOtherAuthorizationSessionsAsync();
                    return null;
                }));
            if (!confirmed) return;
            if (includeCurrent)
            {
                ClearCurrentUser();
                _eventAggregator.PublishLogoutRequested(new LogoutRequestedEvent());
            }
            else await LoadAuthorizationSessionsAsync();
        }

        private void ClearCurrentUser()
        {
            CurrentUserName = MissingNameLabel;
            CurrentUserEmail = MissingEmailLabel;
            CurrentUserStatusText = "Signed out";
        }

        private static string NormalizeIdentityValue(string? value, string fallback) =>
            string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

        private static string MapLocalAgentState(LocalAgentProcessState state)
        {
            return state switch
            {
                LocalAgentProcessState.Unavailable => "Local Agent is not available in this desktop build.",
                LocalAgentProcessState.Starting => "Starting Local Agent.",
                LocalAgentProcessState.Running => "Local Agent is running.",
                LocalAgentProcessState.Reconnecting => "Reconnecting Local Agent.",
                LocalAgentProcessState.Stopping => "Stopping Local Agent.",
                LocalAgentProcessState.Error => "Local Agent needs attention.",
                _ => "Local Agent is stopped.",
            };
        }

        private static string BuildLocalAgentIssueText(LocalAgentProcessStateChangedEventArgs e)
        {
            if (e.Severity == LocalAgentProcessSeverity.Info || e.Reason == LocalAgentProcessReason.Normal)
            {
                return string.Empty;
            }

            return e.Reason switch
            {
                LocalAgentProcessReason.AuthFailed or LocalAgentProcessReason.AuthMissing => "Last issue: sign in again before starting Local Agent.",
                LocalAgentProcessReason.BackendUnreachable => "Last issue: GAIA backend could not be reached.",
                LocalAgentProcessReason.HelperMissing => "Last issue: local runtime is not available in this desktop build.",
                LocalAgentProcessReason.SessionExpired => "Last issue: local-agent session expired.",
                LocalAgentProcessReason.SessionVerificationFailed => "Last issue: session verification failed.",
                LocalAgentProcessReason.DeviceRevoked => "Last issue: this device was revoked.",
                LocalAgentProcessReason.PermissionDenied => "Last issue: action blocked by local-agent permissions.",
                LocalAgentProcessReason.WebSocketClosed => "Last issue: WebSocket connection closed.",
                LocalAgentProcessReason.WebSocketError => "Last issue: WebSocket connection failed.",
                LocalAgentProcessReason.HeartbeatFailed => "Last issue: heartbeat failed.",
                LocalAgentProcessReason.ProcessExited => "Last issue: Local Agent exited unexpectedly.",
                _ => string.IsNullOrWhiteSpace(e.Message) ? "Last issue: Local Agent needs attention." : $"Last issue: {e.Message}",
            };
        }

        public async Task LoadConnectedDevicesAsync(bool showLoading = true)
        {
            if (showLoading)
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    IsLoadingConnectedDevices = true;
                    ConnectedDevicesStatusText = string.Empty;
                });
            }

            try
            {
                var devices = await _connectedDevicesService.ListDevicesAsync();
                var compactDevices = CompactConnectedDevicesForDisplay(devices, includeRevoked: true);
                var deviceEvents = await LoadRecentConnectedDeviceEventsAsync(compactDevices);
                var rules = await LoadConnectedDeviceRulesSafeAsync();
                var recentCommands = await LoadRecentCommandSnapshotAsync();

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    _localAgentProcessService.SyncStateFromDevices(devices);
                    _latestConnectedDevices = devices;
                    UpdateConnectedDeviceOverviewCommands(recentCommands);
                    if (recentCommands != null)
                    {
                        _failedCommandSnapshotCount = recentCommands.Count(command => new ConnectedDeviceCommandHistoryItemViewModel(command).IsFailed);
                        OnPropertyChanged(nameof(ConnectedDeviceFailedCommandCount));
                    }
                    _latestConnectedDeviceEvents = deviceEvents;
                    _latestDisplayConnectedDevices = compactDevices;
                    _revokedConnectedDeviceCount = _latestDisplayConnectedDevices.Count(IsRevokedDevice);
                    OnPropertyChanged(nameof(HasRevokedConnectedDevices));
                    OnPropertyChanged(nameof(HiddenRevokedConnectedDeviceCount));
                    ApplyConnectedDeviceDisplayFilter();
                    ConnectedDeviceEventRules = new ObservableCollection<ConnectedDeviceEventRuleViewModel>(
                        rules.Select(rule => new ConnectedDeviceEventRuleViewModel(rule, _latestConnectedDevices)));
                    RefreshConnectedDeviceRuleEventTypeOptions();
                    LocalAgentProcessStatusText = MapLocalAgentState(_localAgentProcessService.State);
                    OnPropertyChanged(nameof(IsLocalAgentAvailable));
                    OnPropertyChanged(nameof(IsLocalAgentRunning));
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load connected devices.");
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    ConnectedDevicesStatusText = "Could not load connected devices.";
                });
            }
            finally
            {
                if (showLoading)
                {
                    await _dispatcherService.RunOnUIThreadAsync(() =>
                    {
                        IsLoadingConnectedDevices = false;
                    });
                }
            }
        }

        private async Task OpenConnectedDeviceConversationAsync(string? conversationId)
        {
            if (string.IsNullOrWhiteSpace(conversationId) || _conversationService == null) return;
            var revision = ++_conversationNavigationRevision;
            try
            {
                var conversation = await _conversationService.GetConversationByIdAsync(conversationId);
                if (revision != _conversationNavigationRevision) return;
                if (conversation == null) { ConnectedDevicesStatusText = "This conversation is no longer available."; return; }
                _navigationService.NavigateTo(NavigationPageKeys.ChatPage, ConversationDto.FromConversation(conversation));
            }
            catch { if (revision == _conversationNavigationRevision) ConnectedDevicesStatusText = "The conversation could not be opened. Refresh and try again."; }
        }

        private async Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>?> LoadRecentCommandSnapshotAsync()
        {
            try { return await _connectedDevicesService.ListCommandsAsync(limit: ConnectedDeviceCommandsPageSize); }
            catch { return null; }
        }

        private async Task LoadConnectedDeviceRuntimesAsync()
        {
            try
            {
                var runtimes = await _connectedDevicesService.ListDeviceRuntimesAsync();
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    var currentRuntimeName = ConnectedDeviceEnrollmentRuntime.Trim();
                    ConnectedDeviceRuntimes = new ObservableCollection<ConnectedDeviceRuntime>(AppendCustomLocalAgentRuntime(runtimes));
                    if (ConnectedDeviceRuntimes.Count > 0)
                    {
                        var current = ConnectedDeviceRuntimes.FirstOrDefault(runtime =>
                            string.Equals(runtime.Name, currentRuntimeName, StringComparison.OrdinalIgnoreCase));
                        if (current != null)
                        {
                            SelectedConnectedDeviceRuntime = current;
                        }
                        else if (!string.IsNullOrWhiteSpace(currentRuntimeName))
                        {
                            SelectedConnectedDeviceRuntime = ConnectedDeviceRuntimes.FirstOrDefault(IsCustomLocalAgentRuntime);
                            ConnectedDeviceEnrollmentRuntime = currentRuntimeName;
                        }
                        else
                        {
                            SelectedConnectedDeviceRuntime = ConnectedDeviceRuntimes[0];
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to load connected device runtimes: {ex.Message}");
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    ConnectedDeviceRuntimes = new ObservableCollection<ConnectedDeviceRuntime>();
                    SelectedConnectedDeviceRuntime = null;
                    IsCustomConnectedDeviceEnrollmentRuntime = false;
                });
            }
        }

        private async Task<IReadOnlyList<ConnectedDeviceEventRule>> LoadConnectedDeviceRulesSafeAsync()
        {
            try
            {
                return await _connectedDevicesService.ListEventRulesAsync(limit: 100);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to load connected device rules: {ex.Message}");
                return Array.Empty<ConnectedDeviceEventRule>();
            }
        }

        private void ApplyConnectedDeviceDisplayFilter()
        {
            _latestDisplayConnectedDevices = CompactConnectedDevicesForDisplay(_latestConnectedDevices, includeRevoked: ShowRevokedConnectedDevices);
            var displayedDevices = _latestDisplayConnectedDevices
                .Select(device => new ConnectedDeviceViewModel(device, GetRecentEventsForDevice(device.Id)))
                .OrderBy(device => device.StatusSortRank)
                .ThenByDescending(device => device.LastSeenSortValue)
                .ThenBy(device => device.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            ConnectedDevices = new ObservableCollection<ConnectedDeviceViewModel>(displayedDevices);
            ConnectedDevicesStatusText = GetConnectedDevicesStatusText(displayedDevices.Count);
            OnPropertyChanged(nameof(HiddenRevokedConnectedDeviceCount));
        }

        private IReadOnlyList<ConnectedDeviceEvent> GetRecentEventsForDevice(string deviceId)
        {
            return _latestConnectedDeviceEvents.TryGetValue(deviceId, out var events)
                ? events
                : Array.Empty<ConnectedDeviceEvent>();
        }

        private async Task<IReadOnlyDictionary<string, IReadOnlyList<ConnectedDeviceEvent>>> LoadRecentConnectedDeviceEventsAsync(List<ConnectedDevice> devices)
        {
            if (devices.Count == 0)
            {
                return new Dictionary<string, IReadOnlyList<ConnectedDeviceEvent>>();
            }

            var eventTasks = devices
                .Where(device => !IsRevokedDevice(device))
                .Select(async device =>
                {
                    try
                    {
                        var events = await _connectedDevicesService.ListEventsAsync(device.Id, limit: 3);
                        return (device.Id, Events: events);
                    }
                    catch (Exception ex)
                    {
                        _loggerService.Warn($"Failed to load recent connected device events for {device.Id}: {ex.Message}");
                        return (device.Id, Events: (IReadOnlyList<ConnectedDeviceEvent>)Array.Empty<ConnectedDeviceEvent>());
                    }
                })
                .ToArray();

            var results = await Task.WhenAll(eventTasks);
            return results.ToDictionary(result => result.Id, result => result.Events);
        }

        private async Task OpenConnectedDeviceEventsAsync(ConnectedDeviceViewModel? device)
        {
            if (device == null)
            {
                return;
            }

            SelectedConnectedDeviceEventsDevice = device;
            ConnectedDeviceEvents = new ObservableCollection<ConnectedDeviceEventViewModel>();
            ConnectedDeviceEventsStatusText = string.Empty;
            _connectedDeviceEventsOffset = 0;
            HasMoreConnectedDeviceEvents = true;
            IsConnectedDeviceEventsDialogOpen = true;
            await LoadConnectedDeviceEventsDialogAsync(device, isLoadingMore: false);
        }

        private async Task LoadMoreConnectedDeviceEventsAsync()
        {
            var device = SelectedConnectedDeviceEventsDevice;
            if (device == null || IsLoadingConnectedDeviceEvents || IsLoadingMoreConnectedDeviceEvents)
            {
                return;
            }

            await LoadConnectedDeviceEventsDialogAsync(device, isLoadingMore: true);
        }

        private async Task LoadConnectedDeviceEventsDialogAsync(ConnectedDeviceViewModel device, bool isLoadingMore)
        {
            if (isLoadingMore)
            {
                IsLoadingMoreConnectedDeviceEvents = true;
            }
            else
            {
                IsLoadingConnectedDeviceEvents = true;
            }

            ConnectedDeviceEventsStatusText = string.Empty;

            try
            {
                var events = await _connectedDevicesService.ListEventsAsync(device.Id, ConnectedDeviceEventsPageSize, _connectedDeviceEventsOffset);
                var eventViewModels = events
                    .Select(deviceEvent => new ConnectedDeviceEventViewModel(deviceEvent, device.GetEventDisplayLabel(deviceEvent.EventType)))
                    .ToList();

                if (isLoadingMore)
                {
                    foreach (var eventViewModel in eventViewModels)
                    {
                        ConnectedDeviceEvents.Add(eventViewModel);
                    }

                    OnPropertyChanged(nameof(HasConnectedDeviceEvents));
                    OnPropertyChanged(nameof(HasNoConnectedDeviceEvents));
                    OnPropertyChanged(nameof(ConnectedDeviceEventsDialogSummary));
                }
                else
                {
                    ConnectedDeviceEvents = new ObservableCollection<ConnectedDeviceEventViewModel>(eventViewModels);
                }

                _connectedDeviceEventsOffset += eventViewModels.Count;
                HasMoreConnectedDeviceEvents = eventViewModels.Count == ConnectedDeviceEventsPageSize;
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to load connected device events for {device.Id}: {ex.Message}");
                ConnectedDeviceEventsStatusText = isLoadingMore
                    ? "Could not load more events."
                    : "Failed to load device events.";
                HasMoreConnectedDeviceEvents = false;
            }
            finally
            {
                IsLoadingConnectedDeviceEvents = false;
                IsLoadingMoreConnectedDeviceEvents = false;
            }
        }

        private async Task SelectConnectedDevicesFleetTabAsync(string? tab)
        {
            var normalized = string.IsNullOrWhiteSpace(tab) ? OverviewTab : tab.Trim().ToLowerInvariant();
            if (normalized is not (OverviewTab or "devices" or "live" or "rules" or "events" or CommandsTab))
            {
                normalized = OverviewTab;
            }

            SelectedConnectedDevicesFleetTab = normalized;
            if (normalized == "events")
            {
                await LoadConnectedDeviceFleetEventsAsync(isLoadingMore: false);
            }

            if (normalized == CommandsTab)
            {
                await OpenConnectedDeviceCommandsAsync(CommandFilterDevice);
            }
        }

        private async Task LoadMoreConnectedDeviceFleetEventsAsync()
        {
            if (IsLoadingConnectedDeviceFleetEvents || IsLoadingMoreConnectedDeviceFleetEvents)
            {
                return;
            }

            await LoadConnectedDeviceFleetEventsAsync(isLoadingMore: true);
        }

        private async Task LoadConnectedDeviceFleetEventsAsync(bool isLoadingMore)
        {
            if (!isLoadingMore && !EventHistoryRange.IsValid) { ConnectedDeviceFleetEventsStatusText = EventHistoryRange.Error; return; }
            var revision = isLoadingMore ? _eventsQueryRevision : ++_eventsQueryRevision;
            if (!isLoadingMore)
                CaptureEventsQuery();
            var query = _eventQuery;
            if (isLoadingMore)
            {
                IsLoadingMoreConnectedDeviceFleetEvents = true;
            }
            else
            {
                IsLoadingConnectedDeviceFleetEvents = true;
                _connectedDeviceFleetEventsOffset = 0;
            }

            ConnectedDeviceFleetEventsStatusText = string.Empty;

            try
            {
                var events = await _connectedDevicesService.ListFleetEventsAsync(deviceId: query.DeviceId, eventType: query.EventType, severity: query.Severity, hasMedia: query.HasMedia, limit: ConnectedDeviceEventsPageSize, offset: _connectedDeviceFleetEventsOffset, fromTime: query.From, beforeTime: query.To);
                if (revision != _eventsQueryRevision) return;
                ApplyFleetEvents(events, isLoadingMore);
            }
            catch (Exception ex)
            {
                if (revision != _eventsQueryRevision) return;
                _loggerService.Warn($"Failed to load connected device fleet events: {ex.Message}");
                ConnectedDeviceFleetEventsStatusText = isLoadingMore
                    ? "Could not load more events."
                    : "Failed to load fleet events.";
                HasMoreConnectedDeviceFleetEvents = false;
            }
            finally
            {
                if (revision == _eventsQueryRevision) { IsLoadingConnectedDeviceFleetEvents = false; IsLoadingMoreConnectedDeviceFleetEvents = false; }
            }
        }

        private void CaptureEventsQuery()
        {
            _eventQuery = (EventFilterDevice?.Id, EventFilterType.Trim(), EventFilterSeverity == "all" ? null : EventFilterSeverity, EventFilterHasMedia ? true : null, EventHistoryRange.From, EventHistoryRange.To);
        }

        private void ApplyFleetEvents(IReadOnlyList<ConnectedDeviceEvent> events, bool isLoadingMore)
        {
            var eventViewModels = events
                .Select(deviceEvent =>
                {
                    var device = _latestConnectedDevices.FirstOrDefault(candidate => string.Equals(candidate.Id, deviceEvent.DeviceId, StringComparison.OrdinalIgnoreCase));
                    var label = device == null ? deviceEvent.EventType : new ConnectedDeviceViewModel(device).GetEventDisplayLabel(deviceEvent.EventType);
                    return new ConnectedDeviceEventViewModel(deviceEvent, label, device?.Label ?? device?.DeviceName);
                })
                .ToList();

            if (isLoadingMore)
            {
                foreach (var eventViewModel in eventViewModels)
                {
                    ConnectedDeviceFleetEvents.Add(eventViewModel);
                }

                OnPropertyChanged(nameof(HasConnectedDeviceFleetEvents));
                OnPropertyChanged(nameof(HasNoConnectedDeviceFleetEvents));
            }
            else
            {
                ConnectedDeviceFleetEvents = new ObservableCollection<ConnectedDeviceEventViewModel>(eventViewModels);
            }

            _connectedDeviceFleetEventsOffset += eventViewModels.Count;
            HasMoreConnectedDeviceFleetEvents = eventViewModels.Count == ConnectedDeviceEventsPageSize;
        }

        private async Task OpenConnectedDeviceCommandsAsync(ConnectedDeviceViewModel? device)
        {
            CommandFilterDevice = device;
            _selectedConnectedDeviceCommandsDevice = device;
            OnPropertyChanged(nameof(ConnectedDeviceCommandsScopeText));
            ConnectedDeviceCommands = new ObservableCollection<ConnectedDeviceCommandHistoryItemViewModel>();
            _connectedDeviceCommandsOffset = 0;
            HasMoreConnectedDeviceCommands = true;
            SelectedConnectedDevicesFleetTab = CommandsTab;
            await LoadConnectedDeviceCommandsAsync(isLoadingMore: false);
        }

        private async Task LoadMoreConnectedDeviceCommandsAsync()
        {
            if (IsLoadingConnectedDeviceCommands || IsLoadingMoreConnectedDeviceCommands)
            {
                return;
            }

            await LoadConnectedDeviceCommandsAsync(isLoadingMore: true);
        }

        private async Task LoadConnectedDeviceCommandsAsync(bool isLoadingMore)
        {
            if (!isLoadingMore && !CommandHistoryRange.IsValid) { ConnectedDeviceCommandsStatusText = CommandHistoryRange.Error; return; }
            var revision = isLoadingMore ? _commandsQueryRevision : ++_commandsQueryRevision;
            if (!isLoadingMore)
                CaptureCommandsQuery();
            var query = _commandQuery;
            if (isLoadingMore)
            {
                IsLoadingMoreConnectedDeviceCommands = true;
            }
            else
            {
                IsLoadingConnectedDeviceCommands = true;
                _connectedDeviceCommandsOffset = 0;
            }

            ConnectedDeviceCommandsStatusText = string.Empty;

            try
            {
                var commands = await _connectedDevicesService.ListCommandsAsync(deviceId: query.DeviceId, status: query.Status, action: query.Action, runtimeKind: query.Runtime, limit: ConnectedDeviceCommandsPageSize, offset: _connectedDeviceCommandsOffset, fromTime: query.From, beforeTime: query.To);
                if (revision != _commandsQueryRevision) return;
                ApplyCommands(commands, isLoadingMore);
            }
            catch (Exception ex)
            {
                if (revision != _commandsQueryRevision) return;
                _loggerService.Warn($"Failed to load connected device commands: {ex.Message}");
                ConnectedDeviceCommandsStatusText = isLoadingMore
                    ? "Could not load more commands."
                    : "Failed to load command history.";
                HasMoreConnectedDeviceCommands = false;
            }
            finally
            {
                if (revision == _commandsQueryRevision) { IsLoadingConnectedDeviceCommands = false; IsLoadingMoreConnectedDeviceCommands = false; }
            }
        }

        private void CaptureCommandsQuery()
        {
            _commandQuery = (_selectedConnectedDeviceCommandsDevice?.Id, CommandFilterStatus == "all" ? null : CommandFilterStatus, CommandFilterAction.Trim(), CommandFilterRuntime == "all" ? null : CommandFilterRuntime, CommandHistoryRange.From, CommandHistoryRange.To);
        }

        private void ApplyCommands(IReadOnlyList<ConnectedDeviceCommandHistoryItem> commands, bool isLoadingMore)
        {
            var commandViewModels = commands.Select(command => new ConnectedDeviceCommandHistoryItemViewModel(command)).ToList();

            if (isLoadingMore)
            {
                foreach (var commandViewModel in commandViewModels)
                {
                    ConnectedDeviceCommands.Add(commandViewModel);
                }

                OnPropertyChanged(nameof(HasConnectedDeviceCommands));
                OnPropertyChanged(nameof(HasNoConnectedDeviceCommands));
                OnPropertyChanged(nameof(ConnectedDeviceRecentCommandCount));
                OnPropertyChanged(nameof(ConnectedDeviceFailedCommandCount));
            }
            else
            {
                ConnectedDeviceCommands = new ObservableCollection<ConnectedDeviceCommandHistoryItemViewModel>(commandViewModels);
            }

            _connectedDeviceCommandsOffset += commandViewModels.Count;
            HasMoreConnectedDeviceCommands = commandViewModels.Count == ConnectedDeviceCommandsPageSize;
        }

        private string GetConnectedDevicesStatusText(int displayedDeviceCount)
        {
            if (displayedDeviceCount > 0)
            {
                if (HiddenRevokedConnectedDeviceCount > 0)
                    return $"{HiddenRevokedConnectedDeviceCount} revoked {(HiddenRevokedConnectedDeviceCount == 1 ? "device is" : "devices are")} hidden.";

                return string.Empty;
            }

            if (_latestConnectedDevices.Count == 0)
            {
                return "No connected devices yet.";
            }

            return "No active connected devices. Revoked devices are hidden.";
        }

        private async Task OpenConnectedDeviceEnrollmentAsync()
        {
            ConnectedDeviceEnrollmentStatusText = string.Empty;
            await LoadConnectedDeviceRuntimesAsync();
            IsConnectedDeviceEnrollmentOpen = true;
            _ = SafeRunAsync(LoadConnectedDeviceEnrollmentsAsync, "LoadConnectedDeviceEnrollmentsAsync");
        }

        private async Task LoadConnectedDeviceEnrollmentsAsync()
        {
            try
            {
                var enrollments = await _connectedDevicesService.ListEnrollmentsAsync(limit: 8);
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    ConnectedDeviceEnrollments = new ObservableCollection<ConnectedDeviceEnrollment>(enrollments);
                });
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to load connected device enrollments: {ex.Message}");
            }
        }

        private async Task CreateConnectedDeviceEnrollmentAsync()
        {
            if (IsCreatingConnectedDeviceEnrollment) return;
            IsCreatingConnectedDeviceEnrollment = true;
            ConnectedDeviceEnrollmentStatusText = "Creating enrollment code.";

            try
            {
                var runtime = ConnectedDeviceEnrollmentRuntime.Trim();
                if (string.IsNullOrWhiteSpace(runtime))
                {
                    ConnectedDeviceEnrollmentStatusText = "Choose or enter a device runtime before creating a code.";
                    return;
                }

                if ((IsCustomConnectedDeviceEnrollmentRuntime || !HasConnectedDeviceRuntimes)
                    && !ConnectedDeviceRuntimeNamePattern.IsMatch(runtime))
                {
                    ConnectedDeviceEnrollmentStatusText = "Runtime names can use letters, numbers, '.', '_', '-', and ':'.";
                    return;
                }

                if (runtime.Length > 80)
                {
                    ConnectedDeviceEnrollmentStatusText = "Runtime names must be 80 characters or fewer.";
                    return;
                }

                if (!ConnectedDeviceEnrollmentTransports.Contains(ConnectedDeviceEnrollmentTransport))
                {
                    ConnectedDeviceEnrollmentStatusText = "Choose an available transport before creating a code.";
                    return;
                }

                var result = await _connectedDevicesService.CreateEnrollmentAsync(new CreateConnectedDeviceEnrollmentRequest
                {
                    Label = string.IsNullOrWhiteSpace(ConnectedDeviceEnrollmentLabel) ? null : ConnectedDeviceEnrollmentLabel.Trim(),
                    DeviceKind = string.IsNullOrWhiteSpace(ConnectedDeviceEnrollmentDeviceKind) ? null : ConnectedDeviceEnrollmentDeviceKind.Trim(),
                    DeviceName = string.IsNullOrWhiteSpace(ConnectedDeviceEnrollmentDeviceName) ? null : ConnectedDeviceEnrollmentDeviceName.Trim(),
                    RuntimeKind = IsCustomConnectedDeviceEnrollmentRuntime ? LocalAgentTab : SelectedConnectedDeviceRuntime?.RuntimeKind ?? LocalAgentTab,
                    Transport = ConnectedDeviceEnrollmentTransport,
                    ExpiresInMinutes = ConnectedDeviceEnrollmentExpiresInMinutes,
                });

                ConnectedDeviceEnrollmentCode = result.UserCode;
                var transport = result.Enrollment.RequestedTransport ?? ConnectedDeviceEnrollmentTransport;
                ConnectedDeviceEnrollmentCommand = $"yarn device:enroll --runtime {runtime} --transport {transport} --code {result.UserCode} --backend {NormalizeApiBaseUrl(_appSettingsService.ApiBaseUrl)}";
                ConnectedDeviceEnrollmentStartCommand = $"yarn device:start --runtime {runtime} --transport {transport}";
                ConnectedDeviceEnrollmentStatusText = $"Code expires at {result.Enrollment.ExpiresAt.LocalDateTime:g}.";
                HasConnectedDeviceEnrollmentResult = true;
                await LoadConnectedDeviceEnrollmentsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to create connected device enrollment.");
                ConnectedDeviceEnrollmentStatusText = "Could not create an enrollment code. Check your connection and try again.";
            }
            finally
            {
                IsCreatingConnectedDeviceEnrollment = false;
            }
        }

        private async Task RevokeConnectedDeviceEnrollmentAsync(ConnectedDeviceEnrollment? enrollment)
        {
            if (enrollment == null || !enrollment.CanRevoke || string.IsNullOrWhiteSpace(enrollment.Id))
            {
                return;
            }

            try
            {
                await _connectedDevicesService.RevokeEnrollmentAsync(enrollment.Id);
                ConnectedDeviceEnrollmentStatusText = "Pairing code canceled.";
                await LoadConnectedDeviceEnrollmentsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to cancel connected device enrollment: {ex.Message}");
                ConnectedDeviceEnrollmentStatusText = "Could not cancel the pairing code.";
            }
        }

        private async Task RotateConnectedDeviceCredentialAsync(ConnectedDeviceViewModel? device)
        {
            if (device == null || !device.CanRotate)
            {
                return;
            }

            try
            {
                ConnectedDeviceRotationStatusText = "Rotating device key.";
                var result = await _connectedDevicesService.RotateDeviceCredentialAsync(device.Id);
                var runtime = string.IsNullOrWhiteSpace(device.RuntimeName) ? "<runtime>" : device.RuntimeName;
                ConnectedDeviceRotationKey = result.DeviceKey;
                ConnectedDeviceRotationImportCommand = $"GAIA_DEVICE_KEY=<paste-key-from-GAIA> yarn device:credentials import --runtime {runtime} --backend {NormalizeApiBaseUrl(_appSettingsService.ApiBaseUrl)} --device-id {result.DeviceId}";
                ConnectedDeviceRotationStatusText = "New device key created. Copy it now; GAIA cannot show it again.";
                HasConnectedDeviceRotationResult = true;
                await LoadConnectedDevicesAsync(showLoading: false);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to rotate connected device credential: {ex.Message}");
                ConnectedDeviceRotationStatusText = "Could not rotate the device key.";
            }
        }

        private async Task SaveConnectedDeviceRuleAsync()
        {
            if (_isSavingConnectedDeviceRule) return;
            var eventType = ConnectedDeviceRuleEventType.Trim();
            if (string.IsNullOrWhiteSpace(eventType))
            {
                ConnectedDeviceRuleStatusText = "Event type is required.";
                return;
            }

            if (!ConnectedDeviceRuleEffects.Any(effect => effect.Enabled))
            {
                ConnectedDeviceRuleStatusText = "Enable at least one effect.";
                return;
            }

            try
            {
                _isSavingConnectedDeviceRule = true;
                var effects = BuildConnectedDeviceRuleEffects();
                var condition = RuleCondition.Build();
                if (RuleTriggerDeviceId != null && !_latestConnectedDevices.Any(device => device.Id == RuleTriggerDeviceId && device.Status != RevokedStatus))
                    throw new InvalidOperationException("The saved trigger device is unavailable. Choose a device or explicitly clear the binding.");

                if (string.IsNullOrWhiteSpace(_connectedDeviceRuleId))
                {
                    await _connectedDevicesService.CreateEventRuleAsync(new CreateConnectedDeviceEventRuleRequest
                    {
                        Name = string.IsNullOrWhiteSpace(ConnectedDeviceRuleName) ? null : ConnectedDeviceRuleName.Trim(),
                        Enabled = ConnectedDeviceRuleEnabled,
                        DeviceId = RuleTriggerDeviceId,
                        EventType = eventType,
                        Condition = condition,
                        CooldownSeconds = ConnectedDeviceRuleCooldownSeconds,
                        FailureBackoffSeconds = ConnectedDeviceRuleFailureBackoffSeconds,
                        HourlyAttemptLimit = ConnectedDeviceRuleHourlyAttemptLimit,
                        Effects = effects,
                    });
                    ConnectedDeviceRuleStatusText = "Device rule created.";
                }
                else
                {
                    await _connectedDevicesService.UpdateEventRuleAsync(_connectedDeviceRuleId, new UpdateConnectedDeviceEventRuleRequest
                    {
                        Name = string.IsNullOrWhiteSpace(ConnectedDeviceRuleName) ? null : ConnectedDeviceRuleName.Trim(),
                        Enabled = ConnectedDeviceRuleEnabled,
                        DeviceId = RuleTriggerDeviceId,
                        EventType = eventType,
                        Condition = condition,
                        CooldownSeconds = ConnectedDeviceRuleCooldownSeconds,
                        FailureBackoffSeconds = ConnectedDeviceRuleFailureBackoffSeconds,
                        HourlyAttemptLimit = ConnectedDeviceRuleHourlyAttemptLimit,
                        Effects = effects,
                    });
                    ConnectedDeviceRuleStatusText = "Device rule updated.";
                }

                ResetConnectedDeviceRuleForm();
                IsConnectedDeviceRuleDialogOpen = false;
                await LoadConnectedDevicesAsync(showLoading: false);
            }
            catch (InvalidOperationException ex)
            {
                ConnectedDeviceRuleStatusText = ex.Message;
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to save connected device rule: {ex.Message}");
                ConnectedDeviceRuleStatusText = "Could not save the device rule.";
            }
            finally { _isSavingConnectedDeviceRule = false; }
        }

        private void EditConnectedDeviceRule(ConnectedDeviceEventRuleViewModel? rule)
        {
            if (rule == null)
            {
                return;
            }

            var model = rule.Model;
            _originalRuleTriggerDeviceId = model.DeviceId;
            _connectedDeviceRuleId = model.Id;
            ConnectedDeviceRuleName = model.Name;
            ConnectedDeviceRuleEventType = model.EventType;
            RuleCondition.Load(model.Condition);
            ConnectedDeviceRuleEffects = new ObservableCollection<ConnectedDeviceRuleEffectFormViewModel>(
                (model.Effects.Count == 0 ? new List<ConnectedDeviceEventRuleEffect> { CreateDefaultRuleEffect() } : model.Effects)
                .Select(CreateEffectForm));
            AttachRuleEffectFormHandlers(ConnectedDeviceRuleEffects);
            SelectedConnectedDeviceRuleEffect = ConnectedDeviceRuleEffects.FirstOrDefault();
            ConnectedDeviceRuleCooldownSeconds = model.CooldownSeconds;
            ConnectedDeviceRuleFailureBackoffSeconds = model.FailureBackoffSeconds;
            ConnectedDeviceRuleHourlyAttemptLimit = model.HourlyAttemptLimit;
            ConnectedDeviceRuleEnabled = model.Enabled;
            SelectedConnectedDeviceRuleDevice = FindRuleDevice(model.DeviceId);
            ConnectedDeviceRuleStatusText = "Editing device rule.";
            IsConnectedDeviceRuleDialogOpen = true;
        }

        private async Task ToggleConnectedDeviceRuleAsync(ConnectedDeviceEventRuleViewModel? rule)
        {
            if (rule == null)
            {
                return;
            }

            try
            {
                await _connectedDevicesService.UpdateEventRuleAsync(rule.Id, new UpdateConnectedDeviceEventRuleRequest
                {
                    Enabled = !rule.Enabled,
                });
                ConnectedDeviceRuleStatusText = rule.Enabled ? "Device rule paused." : "Device rule enabled.";
                await LoadConnectedDevicesAsync(showLoading: false);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to toggle connected device rule: {ex.Message}");
                ConnectedDeviceRuleStatusText = "Could not update the device rule.";
            }
        }

        private async Task DeleteConnectedDeviceRuleAsync(ConnectedDeviceEventRuleViewModel? rule)
        {
            if (rule == null)
            {
                return;
            }

            try
            {
                await _connectedDevicesService.DeleteEventRuleAsync(rule.Id);
                ConnectedDeviceRuleStatusText = "Device rule deleted.";
                await LoadConnectedDevicesAsync(showLoading: false);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to delete connected device rule: {ex.Message}");
                ConnectedDeviceRuleStatusText = "Could not delete the device rule.";
            }
        }

        private List<ConnectedDeviceEventRuleEffect> BuildConnectedDeviceRuleEffects()
        {
            if (ConnectedDeviceRuleEffects.Count > 10) throw new InvalidOperationException("A rule can contain at most 10 effects.");
            return ConnectedDeviceRuleEffects.Select(effect => effect.BuildEffect(_latestConnectedDevices, RuleTriggerDeviceId)).ToList();
        }

        private ConnectedDeviceViewModel? FindRuleDevice(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var existing = ConnectedDevices.FirstOrDefault(device => device.Id == id);
            if (existing != null) return existing;
            var unavailable = new ConnectedDeviceViewModel(new ConnectedDevice { Id = id, Label = "Unavailable saved device", Status = RevokedStatus });
            return unavailable;
        }

        private void MoveRuleEffect(ConnectedDeviceRuleEffectFormViewModel? effect, int direction)
        {
            if (effect == null) return;
            var index = ConnectedDeviceRuleEffects.IndexOf(effect);
            var destination = index + direction;
            if (index < 0 || destination < 0 || destination >= ConnectedDeviceRuleEffects.Count) return;
            ConnectedDeviceRuleEffects.Move(index, destination);
            SelectedConnectedDeviceRuleEffect = effect;
        }

        private static ConnectedDeviceEventRuleEffect CreateDefaultRuleEffect()
        {
            return new ConnectedDeviceEventRuleEffect
            {
                Id = Guid.NewGuid().ToString("N"),
                Type = NotifyEffect,
                Enabled = true,
                Required = true,
                DelaySeconds = null,
                Delivery = "notification_only",
            };
        }

        private static ConnectedDeviceRuleEffectFormViewModel CreateDefaultEffectForm(string type)
        {
            return new ConnectedDeviceRuleEffectFormViewModel
            {
                Id = Guid.NewGuid().ToString("N"),
                Type = string.IsNullOrWhiteSpace(type) ? NotifyEffect : type,
                Enabled = true,
                Required = true,
                DelayEnabled = false,
                DelaySeconds = null,
                TargetKind = "event_device",
                RequiredPermission = "write",
            };
        }

        private ConnectedDeviceRuleEffectFormViewModel CreateEffectForm(ConnectedDeviceEventRuleEffect effect)
            => ConnectedDeviceRuleEffectFormViewModel.FromModel(effect, ConnectedDevices);

        private void AddConnectedDeviceRuleEffect()
        {
            var effect = CreateDefaultEffectForm(NewConnectedDeviceRuleEffectType);
            AttachRuleEffectFormHandlers(effect);
            ConnectedDeviceRuleEffects.Add(effect);
            SelectedConnectedDeviceRuleEffect = effect;
            RefreshConnectedDeviceRuleActionOptions();
        }

        private void RemoveConnectedDeviceRuleEffect(ConnectedDeviceRuleEffectFormViewModel? effect)
        {
            if (effect == null || ConnectedDeviceRuleEffects.Count <= 1)
            {
                return;
            }

            ConnectedDeviceRuleEffects.Remove(effect);
            SelectedConnectedDeviceRuleEffect = ConnectedDeviceRuleEffects.FirstOrDefault();
            RefreshConnectedDeviceRuleActionOptions();
        }

        private void ResetConnectedDeviceRuleForm()
        {
            _originalRuleTriggerDeviceId = null;
            RuleCondition.Load(null);
            _connectedDeviceRuleId = string.Empty;
            ConnectedDeviceRuleName = string.Empty;
            ConnectedDeviceRuleEventType = ConnectedDeviceRuleEventTypeOptions.FirstOrDefault() ?? string.Empty;
            var defaultEffect = CreateDefaultEffectForm(NotifyEffect);
            AttachRuleEffectFormHandlers(defaultEffect);
            ConnectedDeviceRuleEffects = new ObservableCollection<ConnectedDeviceRuleEffectFormViewModel> { defaultEffect };
            SelectedConnectedDeviceRuleEffect = ConnectedDeviceRuleEffects.FirstOrDefault();
            NewConnectedDeviceRuleEffectType = NotifyEffect;
            ConnectedDeviceRuleCooldownSeconds = 300;
            ConnectedDeviceRuleFailureBackoffSeconds = 60;
            ConnectedDeviceRuleHourlyAttemptLimit = 12;
            ConnectedDeviceRuleEnabled = true;
            SelectedConnectedDeviceRuleDevice = null;
            ConnectedDeviceRuleStatusText = string.Empty;
        }

        private void OpenNewConnectedDeviceRuleDialog()
        {
            ResetConnectedDeviceRuleForm();
            IsConnectedDeviceRuleDialogOpen = true;
        }

        private void RefreshConnectedDeviceRuleEventTypeOptions()
        {
            var eventTypes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var selectedDeviceId = SelectedConnectedDeviceRuleDevice?.Id;

            foreach (var device in _latestConnectedDevices)
            {
                AddDeviceEventTypes(device, eventTypes, selectedDeviceId);
            }

            foreach (var eventsForDevice in _latestConnectedDeviceEvents)
            {
                if (!string.IsNullOrWhiteSpace(selectedDeviceId)
                    && !string.Equals(eventsForDevice.Key, selectedDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var deviceEvent in eventsForDevice.Value)
                {
                    AddEventType(eventTypes, deviceEvent.EventType);
                }
            }

            foreach (var rule in ConnectedDeviceEventRules)
            {
                AddEventType(eventTypes, rule.EventType);
            }

            if (!string.IsNullOrWhiteSpace(ConnectedDeviceRuleEventType))
            {
                AddEventType(eventTypes, ConnectedDeviceRuleEventType);
            }

            ConnectedDeviceRuleEventTypeOptions = new ObservableCollection<string>(eventTypes);
        }

        private void RefreshConnectedDeviceRuleActionOptions()
        {
            RefreshCameraRuleOptions();
            var actions = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var selectedEffect = SelectedConnectedDeviceRuleEffect;
            var targetDevices = GetConnectedDeviceRuleActionTargetDevices(selectedEffect);

            foreach (var device in targetDevices)
            {
                if (device == null)
                {
                    continue;
                }

                foreach (var descriptor in device.ActionDescriptors ?? Enumerable.Empty<DeviceActionDescriptor>())
                {
                    AddActionOption(actions, descriptor.Action);
                }

                foreach (var descriptor in device.LatestConnection?.ActionDescriptors ?? Enumerable.Empty<DeviceActionDescriptor>())
                {
                    AddActionOption(actions, descriptor.Action);
                }

                foreach (var action in device.SupportedActions ?? Enumerable.Empty<string>())
                {
                    AddActionOption(actions, action);
                }

                foreach (var action in device.LatestConnection?.SupportedActions ?? Enumerable.Empty<string>())
                {
                    AddActionOption(actions, action);
                }
            }

            if (!string.IsNullOrWhiteSpace(selectedEffect?.Action))
            {
                AddActionOption(actions, selectedEffect.Action);
            }

            ConnectedDeviceRuleActionOptions = new ObservableCollection<string>(actions);
            RefreshSelectedConnectedDeviceRuleParameters();
        }

        private void AttachRuleEffectFormHandlers(IEnumerable<ConnectedDeviceRuleEffectFormViewModel> effects)
        {
            foreach (var effect in effects)
            {
                AttachRuleEffectFormHandlers(effect);
            }
        }

        private void AttachRuleEffectFormHandlers(ConnectedDeviceRuleEffectFormViewModel effect)
        {
            effect.ActionTargetChanged += (_, _) =>
            {
                if (!ReferenceEquals(effect, SelectedConnectedDeviceRuleEffect))
                {
                    return;
                }

                RefreshConnectedDeviceRuleActionOptions();
            };
        }

        private IEnumerable<ConnectedDevice> GetConnectedDeviceRuleActionTargetDevices(ConnectedDeviceRuleEffectFormViewModel? selectedEffect)
        {
            if (selectedEffect?.IsSpecificDeviceTarget == true && selectedEffect.TargetDevice != null)
            {
                return _latestConnectedDevices.Where(device => string.Equals(device.Id, selectedEffect.TargetDevice.Id, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(SelectedConnectedDeviceRuleDevice?.Id))
            {
                return _latestConnectedDevices.Where(device => string.Equals(device.Id, SelectedConnectedDeviceRuleDevice.Id, StringComparison.OrdinalIgnoreCase));
            }

            return _latestConnectedDevices;
        }

        private void RefreshSelectedConnectedDeviceRuleParameters()
        {
            var selectedEffect = SelectedConnectedDeviceRuleEffect;
            if (selectedEffect?.IsDeviceAction != true || string.IsNullOrWhiteSpace(selectedEffect.Action))
            {
                if (selectedEffect != null)
                {
                    selectedEffect.Parameters = new ObservableCollection<ConnectedDeviceRuleActionParameterFormViewModel>();
                    selectedEffect.ActionMetadataUnavailable = false;
                }

                return;
            }

            var descriptor = FindConnectedDeviceRuleActionDescriptor(selectedEffect);
            if (descriptor?.Parameters is not { Count: > 0 } parameters)
            {
                selectedEffect.Parameters = new ObservableCollection<ConnectedDeviceRuleActionParameterFormViewModel>();
                selectedEffect.ActionMetadataUnavailable = descriptor == null;
                return;
            }

            var existingValues = selectedEffect.ParametersAction == selectedEffect.Action
                ? selectedEffect.Parameters.ToDictionary(parameter => parameter.Name, parameter => parameter.Value, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>();
            var forms = parameters.Select(parameter =>
            {
                var form = new ConnectedDeviceRuleActionParameterFormViewModel(parameter);
                if (existingValues.TryGetValue(parameter.Name, out var value))
                {
                    form.Value = value;
                }
                else if (selectedEffect.OriginalAction == selectedEffect.Action && selectedEffect.OriginalPayload is { ValueKind: JsonValueKind.Object } payload)
                {
                    if (payload.TryGetProperty(parameter.Name, out var originalValue)) form.LoadValue(originalValue);
                    else form.Value = string.Empty;
                }

                return form;
            });

            selectedEffect.Parameters = new ObservableCollection<ConnectedDeviceRuleActionParameterFormViewModel>(forms);
            selectedEffect.ParametersAction = selectedEffect.Action;
            selectedEffect.ActionMetadataUnavailable = false;
        }

        private void RefreshCameraRuleOptions()
        {
            var effect = SelectedConnectedDeviceRuleEffect;
            if (effect?.IsCamera != true) return;
            var sources = effect.GetCameraSources(_latestConnectedDevices, RuleTriggerDeviceId).ToList();
            var sourceIds = sources.Select(source => source.SourceId).Distinct().OrderBy(id => id).ToList();
            var profileIds = sources.Where(source => source.SourceId == effect.SourceId).SelectMany(source => source.Profiles).Select(profile => profile.Id).Distinct().OrderBy(id => id).ToList();
            if (!effect.CameraSourceIds.SequenceEqual(sourceIds))
            {
                effect.CameraSourceIds.Clear();
                foreach (var id in sourceIds) effect.CameraSourceIds.Add(id);
            }
            if (!effect.CameraProfileIds.SequenceEqual(profileIds))
            {
                effect.CameraProfileIds.Clear();
                foreach (var id in profileIds) effect.CameraProfileIds.Add(id);
            }
        }

        private DeviceActionDescriptor? FindConnectedDeviceRuleActionDescriptor(ConnectedDeviceRuleEffectFormViewModel selectedEffect)
        {
            var action = selectedEffect.Action.Trim();
            foreach (var device in GetConnectedDeviceRuleActionTargetDevices(selectedEffect))
            {
                var descriptor = FindActionDescriptor(device.ActionDescriptors, action)
                    ?? FindActionDescriptor(device.LatestConnection?.ActionDescriptors, action);

                if (descriptor != null)
                {
                    return descriptor;
                }
            }

            return null;
        }

        private static DeviceActionDescriptor? FindActionDescriptor(IEnumerable<DeviceActionDescriptor>? descriptors, string action)
        {
            return descriptors?.FirstOrDefault(descriptor => string.Equals(descriptor.Action, action, StringComparison.OrdinalIgnoreCase));
        }

        private static void AddActionOption(SortedSet<string> actions, string? action)
        {
            var trimmed = action?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                actions.Add(trimmed);
            }
        }

        private static void AddDeviceEventTypes(ConnectedDevice device, ISet<string> eventTypes, string? selectedDeviceId)
        {
            if (!string.IsNullOrWhiteSpace(selectedDeviceId)
                && !string.Equals(device.Id, selectedDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            foreach (var descriptor in device.EventDescriptors ?? Enumerable.Empty<DeviceEventDescriptor>())
            {
                AddEventType(eventTypes, descriptor.Event);
            }

            foreach (var descriptor in device.LatestConnection?.EventDescriptors ?? Enumerable.Empty<DeviceEventDescriptor>())
            {
                AddEventType(eventTypes, descriptor.Event);
            }

            foreach (var eventType in device.SupportedEvents ?? Enumerable.Empty<string>())
            {
                AddEventType(eventTypes, eventType);
            }

            foreach (var eventType in device.LatestConnection?.SupportedEvents ?? Enumerable.Empty<string>())
            {
                AddEventType(eventTypes, eventType);
            }
        }

        private static void AddEventType(ISet<string> eventTypes, string? eventType)
        {
            var trimmed = eventType?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                eventTypes.Add(trimmed);
            }
        }

        private void CopyEnrollmentText(string value, string successText)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            try
            {
                _windowsClipboardService.CopyToClipboard(value);
                ConnectedDeviceEnrollmentStatusText = successText;
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to copy connected device enrollment text: {ex.Message}");
                ConnectedDeviceEnrollmentStatusText = "Could not copy to clipboard.";
            }
        }

        private void ApplyConnectedDeviceRuntimeDefaults(ConnectedDeviceRuntime runtime)
        {
            if (string.IsNullOrWhiteSpace(ConnectedDeviceEnrollmentLabel) && !string.IsNullOrWhiteSpace(runtime.DefaultLabel))
            {
                ConnectedDeviceEnrollmentLabel = runtime.DefaultLabel;
            }

            if (string.IsNullOrWhiteSpace(ConnectedDeviceEnrollmentDeviceKind) && !string.IsNullOrWhiteSpace(runtime.DefaultDeviceKind))
            {
                ConnectedDeviceEnrollmentDeviceKind = runtime.DefaultDeviceKind;
            }

            ConnectedDeviceEnrollmentRuntimePlaceholder = runtime.Name;
            ConnectedDeviceEnrollmentDeviceNamePlaceholder = string.IsNullOrWhiteSpace(runtime.ExampleDeviceName)
                ? "Optional, for example workbench-pi"
                : $"Optional, for example {runtime.ExampleDeviceName}";
        }

        private static List<ConnectedDeviceRuntime> AppendCustomLocalAgentRuntime(IReadOnlyList<ConnectedDeviceRuntime> runtimes)
        {
            var list = runtimes
                .Where(runtime => !IsCustomLocalAgentRuntime(runtime))
                .ToList();

            list.Add(new ConnectedDeviceRuntime
            {
                Name = CustomLocalAgentRuntimeName,
                DisplayName = CustomLocalAgentRuntimeDisplayName,
                RuntimeKind = LocalAgentTab,
                Description = "Use this for local-agent runtimes that are not listed in this backend catalog.",
            });

            return list;
        }

        private static bool IsCustomLocalAgentRuntime(ConnectedDeviceRuntime runtime)
        {
            return string.Equals(runtime.Name, CustomLocalAgentRuntimeName, StringComparison.Ordinal);
        }

        private static string NormalizeApiBaseUrl(string apiBaseUrl)
        {
            var trimmed = (apiBaseUrl ?? string.Empty).Trim().TrimEnd('/');
            return string.IsNullOrWhiteSpace(trimmed) ? "http://localhost:3001/api/v1" : trimmed;
        }

        private static List<ConnectedDevice> CompactConnectedDevices(IReadOnlyList<ConnectedDevice> devices)
        {
            return devices
                .GroupBy(GetConnectedDeviceDisplayKey)
                .Select(group => group
                    .OrderBy(device => GetStatusSortRank(device.Status))
                    .ThenByDescending(GetDeviceActivitySortValue)
                    .First())
                .ToList();
        }

        private static List<ConnectedDevice> CompactConnectedDevicesForDisplay(IReadOnlyList<ConnectedDevice> devices, bool includeRevoked)
        {
            var candidates = includeRevoked
                ? devices
                : devices.Where(device => !IsRevokedDevice(device));

            return candidates
                .GroupBy(device => $"{GetConnectedDeviceDisplayKey(device)}|{(IsRevokedDevice(device) ? RevokedStatus : "active")}")
                .Select(group => group
                    .OrderBy(device => GetStatusSortRank(device.Status))
                    .ThenByDescending(GetDeviceActivitySortValue)
                    .First())
                .ToList();
        }

        private static string GetConnectedDeviceDisplayKey(ConnectedDevice device)
        {
            var label = device.Label ?? device.DeviceName ?? "local-agent";
            var platform = device.Platform ?? "unknown";
            var clientKind = device.ClientKind ?? device.LatestConnection?.Metadata?.Client?.Kind ?? "local-agent";
            var clientVersion = device.ClientVersion ?? device.LatestConnection?.Metadata?.Client?.Version ?? "unknown";
            if (label.StartsWith("GAIA Desktop local agent on ", StringComparison.OrdinalIgnoreCase))
            {
                return $"desktop|{label}|{platform}|{clientKind}|{clientVersion}";
            }

            var root = (device.LatestConnection?.AllowedRoots?.FirstOrDefault()
                ?? device.DefaultAllowedRoots?.FirstOrDefault()
                ?? device.LatestConnection?.WorkingDirectory
                ?? device.DefaultWorkingDirectory
                ?? "unknown").ToUpperInvariant();

            return $"{label}|{platform}|{clientKind}|{clientVersion}|{root}";
        }

        private static int GetStatusSortRank(string? status)
        {
            if (string.Equals(status, "online", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            return string.Equals(status, RevokedStatus, StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        }

        private static bool IsRevokedDevice(ConnectedDevice device)
        {
            return string.Equals(device.Status, RevokedStatus, StringComparison.OrdinalIgnoreCase);
        }

        private static DateTimeOffset GetDeviceActivitySortValue(ConnectedDevice device)
        {
            return device.LastSeenAt
                ?? device.LatestConnection?.LastHeartbeatAt
                ?? device.LatestConnection?.ConnectedAt
                ?? device.UpdatedAt;
        }

        private async Task SyncLocalAgentStartupTaskSettingAsync()
        {
            try
            {
                var isEnabled = await _localAgentStartupTaskService.IsEnabledAsync();
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    _isApplyingLocalAgentStartupTaskSetting = true;
                    try
                    {
                        _userSettingsService.Set(UserSettings.LocalAgentStartAtWindowsLogin, isEnabled);
                        OnPropertyChanged(nameof(LocalAgentStartAtWindowsLogin));
                    }
                    finally
                    {
                        _isApplyingLocalAgentStartupTaskSetting = false;
                    }
                });
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Could not inspect Local Agent startup task: {ex.Message}");
            }
        }

        private async Task ApplyLocalAgentStartupTaskSettingAsync(bool enabled, bool previous)
        {
            try
            {
                if (enabled)
                {
                    await _localAgentStartupTaskService.EnableAsync();
                }
                else
                {
                    await _localAgentStartupTaskService.DisableAsync();
                }
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update Local Agent startup task.");
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    _isApplyingLocalAgentStartupTaskSetting = true;
                    try
                    {
                        _userSettingsService.Set(UserSettings.LocalAgentStartAtWindowsLogin, previous);
                        OnPropertyChanged(nameof(LocalAgentStartAtWindowsLogin));
                    }
                    finally
                    {
                        _isApplyingLocalAgentStartupTaskSetting = false;
                    }
                });

                _appNotificationService?.Display(string.IsNullOrWhiteSpace(ex.Message)
                    ? "Could not update the Windows login setting for Local Agent."
                    : ex.Message);
            }
        }

        private async Task StartLocalAgentAsync()
        {
            var result = await _localAgentProcessService.StartAsync(_localAgentStartOptionsProvider.GetSavedOptions());

            LocalAgentProcessStatusText = result.Message;
            OnPropertyChanged(nameof(IsLocalAgentAvailable));
            OnPropertyChanged(nameof(IsLocalAgentRunning));

            if (!result.Success)
            {
                _appNotificationService?.Display(result.Message);
            }

            await LoadConnectedDevicesAsync(showLoading: false);

            if (result.Success)
            {
                _ = SafeRunAsync(RefreshConnectedDevicesAfterLocalAgentStartAsync, "RefreshConnectedDevicesAfterLocalAgentStartAsync");
            }
        }

        private async Task RefreshConnectedDevicesAfterLocalAgentStartAsync()
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(750));
                await LoadConnectedDevicesAsync(showLoading: false);
            }
        }

        private async Task StopLocalAgentAsync()
        {
            await _localAgentProcessService.StopAsync();
            OnPropertyChanged(nameof(IsLocalAgentRunning));
            await LoadConnectedDevicesAsync(showLoading: false);
        }

        private async Task DisconnectConnectedDeviceAsync(ConnectedDeviceViewModel? device)
        {
            if (device == null)
            {
                return;
            }

            try
            {
                await _connectedDevicesService.DisconnectDeviceAsync(device.Id);
                await LoadConnectedDevicesAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to disconnect connected device.");
                _appNotificationService?.Display("Could not disconnect connected device.");
            }
        }

        private async Task RevokeConnectedDeviceAsync(ConnectedDeviceViewModel? device)
        {
            if (device == null || device.IsRevoked || _revocationPending) return;
            if (_dialogService == null) { ConnectedDevicesStatusText = "Device revocation confirmation is unavailable."; return; }
            _revocationPending = true;
            var reconcile = false;
            try
            {
                await _dialogService.ShowDeleteDialogAsync(new GaiaDesktop.Shared.Models.Dialogs.DeleteConfirmationRequest(
                    "Revoke device?",
                    $"Revoke {device.Title}? This disconnects the device, invalidates its credentials, and disables associated rules. It must be enrolled again to reconnect. The device stays in your list until you forget it.",
                    "Revoke",
                    async () =>
                    {
                        try
                        {
                            var current = reconcile ? (await _connectedDevicesService.ListDevicesAsync()).FirstOrDefault(candidate => candidate.Id == device.Id) : null;
                            if (!reconcile || (current != null && current.Status != RevokedStatus)) await _connectedDevicesService.RevokeDeviceAsync(device.Id);
                            await LoadConnectedDevicesAsync();
                            return null;
                        }
                        catch
                        {
                            reconcile = true;
                            return "Could not confirm device revocation. Retrying will check its current status first.";
                        }
                    }));
            }
            catch
            {
                ConnectedDevicesStatusText = "Could not open device revocation confirmation.";
            }
            finally { _revocationPending = false; }
        }

        public async Task ForgetConnectedDeviceAsync(ConnectedDeviceViewModel? device)
        {
            if (device == null)
            {
                return;
            }

            if (!device.IsRevoked)
            {
                _appNotificationService?.Display("Only revoked devices can be forgotten.");
                return;
            }

            try
            {
                await _connectedDevicesService.DeleteDeviceAsync(device.Id);
                await LoadConnectedDevicesAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to forget connected device.");
                _appNotificationService?.Display("Could not forget connected device.");
            }
        }

        public async Task LoadPromptsAsync()
        {
            try
            {
                var promptsFromApi = await _promptsService.ListPromptsAsync();
                var prompts = promptsFromApi
                    .OrderByDescending(prompt => prompt.UpdatedAt)
                    .ToList();

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    Prompts = new ObservableCollection<ApiPrompt>(prompts);
                });

                var defaultPromptId = _defaultPromptResolver.ConfiguredPromptId;
                if (!string.IsNullOrEmpty(defaultPromptId))
                {
                    var defaultPrompt = prompts.FirstOrDefault(p => p.Id == defaultPromptId);
                    if (defaultPrompt != null)
                    {
                        var configuredValues = _defaultPromptResolver.GetConfiguredVariables();
                        var requiredVariables = PromptTemplate.ExtractVariables(defaultPrompt.Content);
                        var retainedValues = requiredVariables
                            .Where(configuredValues.ContainsKey)
                            .ToDictionary(
                                name => name,
                                name => configuredValues[name],
                                StringComparer.Ordinal);
                        var rendering = PromptTemplate.Render(defaultPrompt.Content, retainedValues);

                        if (retainedValues.Count != configuredValues.Count)
                            _defaultPromptResolver.SaveConfiguration(defaultPrompt.Id, retainedValues);

                        await _dispatcherService.RunOnUIThreadAsync(() =>
                        {
                            PromptTitle = defaultPrompt.Name;
                            DefaultPromptVariableCount = requiredVariables.Count;
                            DefaultPromptNeedsValues = !rendering.IsComplete;
                        });
                    }
                    else
                    {
                        _defaultPromptResolver.ClearConfiguration();
                        _appNotificationService?.Display("The default prompt is no longer available and was cleared.");
                        await _dispatcherService.RunOnUIThreadAsync(() =>
                        {
                            PromptTitle = null;
                            DefaultPromptVariableCount = 0;
                            DefaultPromptNeedsValues = false;
                            OnPropertyChanged(nameof(DefaultPromptId));
                        });
                    }
                }
                else
                {
                    await _dispatcherService.RunOnUIThreadAsync(() =>
                    {
                        PromptTitle = null;
                        DefaultPromptVariableCount = 0;
                        DefaultPromptNeedsValues = false;
                    });
                }
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error loading prompts");
                _appNotificationService?.Display($"Error loading prompts: {ex.Message}");
            }
        }

        public async Task LoadNotificationPreferencesAsync()
        {
            try
            {
                await _notificationService.EnsureInitializedAsync();
                await _dispatcherService.RunOnUIThreadAsync(SyncNotificationPreferencesFromService);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error loading notification preferences");
                _appNotificationService?.Display($"Error loading notification preferences: {ex.Message}");
            }
        }

        private void SyncNotificationPreferencesFromService()
        {
            var preferences = _notificationService.Preferences;
            // Insights has its own revision-bound editor with the current server channel gates.
            var nextPreferences = NotificationPreferenceCategories.SupportedBy(preferences)
                .Where(category => category != NotificationPreferenceCategories.Insights).Select(category =>
            {
                var preference = preferences?.Categories.TryGetValue(category, out var existingPreference) == true
                    ? existingPreference
                    : new NotificationChannelPreference();

                return new
                {
                    Category = category,
                    preference.Toast,
                    preference.Push,
                };
            }).ToList();

            if (NotificationPreferenceRows.Count == nextPreferences.Count
                && NotificationPreferenceRows.Select(row => row.Category).SequenceEqual(nextPreferences.Select(row => row.Category), StringComparer.Ordinal))
            {
                for (var index = 0; index < NotificationPreferenceRows.Count; index++)
                {
                    NotificationPreferenceRows[index].Update(nextPreferences[index].Toast, nextPreferences[index].Push);
                }

                return;
            }

            NotificationPreferenceRows = new ObservableCollection<NotificationPreferenceRowViewModel>(
                nextPreferences.Select(row => new NotificationPreferenceRowViewModel(
                    row.Category,
                    GetNotificationCategoryLabel(row.Category),
                    GetNotificationCategoryDescription(row.Category),
                    row.Toast,
                    row.Push)));
        }

        private async Task SaveNotificationPreferencesAsync()
        {
            try
            {
                var request = new UpdateNotificationPreferencesRequest
                {
                    Categories = NotificationPreferenceRows.ToDictionary(
                        row => row.Category,
                        row => new NotificationChannelPreference
                        {
                            Toast = row.ToastEnabled,
                            Push = row.PushEnabled,
                        })
                };

                await _notificationService.UpdatePreferencesAsync(request);
                _appNotificationService?.Display("Notification preferences saved.");
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error saving notification preferences");
                _appNotificationService?.Display($"Error saving notification preferences: {ex.Message}");
            }
        }

        public async Task LoadSpeechProviders()
        {
            var voices = await _voiceService.GetVoicesAsync();
            var platforms = voices?.Platforms?.Select(p => p.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList()
                           ?? new List<string>();

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                SpeechProviders = new ObservableCollection<string>(platforms);

                if (SpeechProviders.Count > 0)
                {
                    var savedProvider = _userSettingsService.Get<string>(UserSettings.SpeechProvider);
                    SelectedSpeechProvider = SpeechProviders.FirstOrDefault(
                        provider => string.Equals(provider, savedProvider, StringComparison.OrdinalIgnoreCase))
                        ?? SpeechProviders[0];
                }
            });
        }

        public async Task LoadRealtimeProvidersAsync()
        {
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                IsLoadingRealtimeProviders = true;
                RealtimeProviderStatusMessage = string.Empty;
            });

            try
            {
                var response = await _realtimeProviderService.GetProvidersAsync();
                var models = RealtimeProviderSelection.AvailableModels(await _realtimeProviderService.GetVoiceModelsAsync());
                if (response == null && models.Count == 0)
                {
                    await _dispatcherService.RunOnUIThreadAsync(() =>
                    {
                        RealtimeProviders = [];
                        SelectedRealtimeProvider = null;
                        RealtimeProviderStatusMessage = "Realtime voice options are unavailable. Check your connection and try again.";
                    });
                    return;
                }

                var providers = RealtimeProviderSelection.ForCalls(response, models);
                var savedProvider = _userSettingsService.Get<string>(UserSettings.RealtimeProvider);
                var provider = RealtimeProviderSelection.SelectProvider(providers, savedProvider);
                var savedModel = _userSettingsService.Get<string>(UserSettings.RealtimeModel);
                var savedVoice = _userSettingsService.Get<string>(UserSettings.RealtimeVoice);

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    _voiceModels = models;
                    RealtimeProviders = new ObservableCollection<RealtimeProviderInfoDto>(providers);
                    if (provider == null)
                    {
                        SelectedRealtimeProvider = null;
                        RealtimeProviderStatusMessage = "No realtime voice providers are currently available.";
                        return;
                    }

                    _selectedRealtimeProvider = provider;
                    OnPropertyChanged(nameof(SelectedRealtimeProvider));
                    OnPropertyChanged(nameof(SelectedRealtimeModel));
                    // Keep the user's settings if a preferred deployment is temporarily absent.
                    SetVoiceDefaults(provider, savedModel, savedVoice);
                    if (SelectedRealtimeVoice == null)
                    {
                        RealtimeProviderStatusMessage = $"{provider.DisplayName} does not currently provide a realtime voice.";
                    }
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load realtime voice providers.");
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    RealtimeProviders = [];
                    SelectedRealtimeProvider = null;
                    RealtimeProviderStatusMessage = "Realtime voice options are unavailable. Check your connection and try again.";
                });
            }
            finally
            {
                await _dispatcherService.RunOnUIThreadAsync(() => IsLoadingRealtimeProviders = false);
            }
        }

        public async Task LoadVoicesAsync()
        {
            // Ensure last selection wins (prevents “wrong voices” if user switches quickly)
            var requestVersion = Interlocked.Increment(ref _voicesRequestVersion);

            try
            {
                var selectedSpeechProvider = _userSettingsService.Get<string>(UserSettings.SpeechProvider) ?? string.Empty;
                var voicesByPlatform = await _voiceService.GetVoicesAsync();
                var speechCatalog = await _modelManagerService.FetchSpeechModelsFromApi();

                List<string> voiceNames = voicesByPlatform?.Platforms
                    ?.Where(p => string.Equals(p.Name, selectedSpeechProvider, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(p => p.Voices.Select(v => v.Name))
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n)
                    .ToList()
                    ?? new List<string>();

                // Only apply if this is still the latest request
                if (requestVersion != _voicesRequestVersion)
                    return;

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    var savedVoice = _userSettingsService.Get<string>(UserSettings.VoiceName);
                    VoiceNames = new ObservableCollection<string>(voiceNames);
                    SpeechModels = new ObservableCollection<string>(
                        speechCatalog.Where(model => model.Type == "text_to_speech" &&
                            string.Equals(model.Provider, selectedSpeechProvider, StringComparison.OrdinalIgnoreCase)).Select(model => model.Id).Prepend(DefaultProviderLabel));
                    var key = UserSettings.TtsModelKey(selectedSpeechProvider);
                    if (_userSettingsService.Get<string?>(key, null) == null)
                    {
                        var legacy = _userSettingsService.Get<string>(UserSettings.SpeechModel);
                        var match = UserSettings.FindLegacyTtsModel(speechCatalog, selectedSpeechProvider, legacy);
                        if (match != null) _userSettingsService.Set(key, match);
                    }
                    OnPropertyChanged(nameof(SelectedSpeechModel));
                    var selectedVoice = voiceNames.FirstOrDefault(
                        voice => string.Equals(voice, savedVoice, StringComparison.OrdinalIgnoreCase))
                        ?? voiceNames.FirstOrDefault();
                    if (selectedVoice != null)
                    {
                        SelectedVoiceName = selectedVoice;
                    }

                    OnPropertyChanged(nameof(SelectedVoiceName));
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error loading voices, starting with empty collection...");

                if (requestVersion != _voicesRequestVersion)
                    return;

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    VoiceNames = new ObservableCollection<string>();
                    SpeechModels = new ObservableCollection<string> { DefaultProviderLabel };
                    OnPropertyChanged(nameof(SelectedSpeechModel));
                    OnPropertyChanged(nameof(SelectedVoiceName));
                });
            }
        }

        public async Task LoadModelsAsync()
        {
            try
            {
                string previousSelectedModel = SelectedModel;
                string previousSelectedImageModel = SelectedImageModel;

                var models = await _modelManagerService.FetchModelsFromApi();
                var imageModels = await _modelManagerService.FetchImageModelsFromApi();

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    Models = new ObservableCollection<string>(models);

                    if (models.Contains(previousSelectedModel))
                        SelectedModel = previousSelectedModel;
                    else if (Models.Contains(_modelManagerService.DefaultModel))
                        SelectedModel = _modelManagerService.DefaultModel;
                    else if (Models.Count > 0)
                        SelectedModel = Models[0];

                    ImageModels = new ObservableCollection<string>(imageModels);

                    if (imageModels.Contains(previousSelectedImageModel))
                        SelectedImageModel = previousSelectedImageModel;
                    else if (ImageModels.Count > 0)
                        SelectedImageModel = "openai/dall-e-3";

                    OnPropertyChanged(nameof(SelectedModel));
                    OnPropertyChanged(nameof(SelectedImageModel));
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error loading models, starting with default collection...");

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    Models = new ObservableCollection<string>();
                });
            }
        }

        public void NavigateBack()
        {
            _navigationService.NavigateBack();
        }

        private static string GetNotificationCategoryLabel(string category)
        {
            return category switch
            {
                NotificationPreferenceCategories.ScheduledTasks => "Scheduled tasks",
                NotificationPreferenceCategories.Security => "Security",
                NotificationPreferenceCategories.AccountRecovery => "Account recovery",
                NotificationPreferenceCategories.Integrations => "Integrations",
                NotificationPreferenceCategories.ConversationResponses => "Conversation responses",
                NotificationPreferenceCategories.DeviceRules => "Device rules",
                _ => category,
            };
        }

        private static string GetNotificationCategoryDescription(string category)
        {
            return category switch
            {
                NotificationPreferenceCategories.ScheduledTasks => "Background runs, scheduled jobs, and video or music generation finishing or failing.",
                NotificationPreferenceCategories.Security => "Password changes, passkeys, TOTP, and other security-sensitive account activity.",
                NotificationPreferenceCategories.AccountRecovery => "Account recovery requests, approvals, and access restoration outcomes.",
                NotificationPreferenceCategories.Integrations => "Integration connect, disconnect, expiry, and reconnect-required events.",
                NotificationPreferenceCategories.ConversationResponses => "Long-running response completions that should surface outside the thread itself.",
                NotificationPreferenceCategories.DeviceRules => "Connected-device event rules, such as motion or sensor alerts.",
                _ => string.Empty,
            };
        }

        // Kept for compatibility if anything calls it. Your XAML triggers the command instead.
        public async void OnLostFocus()
        {
            await LoadVoicesAsync();
        }

        public async Task LoadSettingsCatalogSummariesAsync()
        {
            await _dispatcherService.RunOnUIThreadAsync(() => OnPropertyChanged(nameof(ToolSelectionSummary)));

            try
            {
                var connected = await _integrationsService.GetUserConnectedIntegrationsAsync();
                var accountCount = connected.Integrations.Count(integration =>
                    !string.Equals(integration.AuthType, "app_oauth", StringComparison.OrdinalIgnoreCase));
                var summary = accountCount switch
                {
                    0 => "No accounts connected",
                    1 => "1 account connected",
                    _ => $"{accountCount} accounts connected",
                };
                await _dispatcherService.RunOnUIThreadAsync(() => IntegrationSummary = summary);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load the integrations summary.");
                await _dispatcherService.RunOnUIThreadAsync(
                    () => IntegrationSummary = "Connected-account status unavailable");
            }
        }

    }
}
