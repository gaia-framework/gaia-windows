using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class CalendarApprovalSafetyTests
{
    private static readonly string[] CommonRequiredFields = ["accountEmail", "calendarName", "digest", "sendUpdates", "changes"];
    private static readonly string[] ExistingEventRequiredFields = ["eventId", "expectedVersion", "before"];
    private static readonly string[] DailyRecurrence = ["RRULE:FREQ=DAILY;COUNT=2"];

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public void TimedCalendarPreviewRejectsImpossibleDatesAndRetainsLeapDays(string provider)
    {
        foreach (var (start, end, valid) in new[]
        {
            ("2026-02-30T09:00:00Z", "2026-03-01T10:00:00Z", false),
            ("2026-02-29T09:00:00Z", "2026-03-01T10:00:00Z", false),
            ("2024-02-30T09:00:00+00:00", "2024-03-01T10:00:00+00:00", false),
            ("2026-04-30T09:00:00Z", "2026-04-31T10:00:00Z", false),
            ("2024-02-29T09:00:00Z", "2024-03-01T10:00:00Z", true),
        })
        {
            var payload = Payload(provider, "create");
            var changes = Changes(provider, "create");
            changes["start"] = new { dateTime = start, timeZone = "UTC" };
            changes["end"] = new { dateTime = end, timeZone = "UTC" };
            payload["changes"] = changes;
            var call = new RunApprovalGatedToolCallDto
            {
                ToolName = $"{provider}_calendar_create",
                RequestedPayloadPreview = JsonSerializer.SerializeToElement(payload),
            };
            var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
            model.ConfigureActions((_, _) => Task.CompletedTask, _ => { });

            Assert.Equal(valid, model.CanApproveDecision);
            Assert.Equal(valid, new VoiceApprovalCallViewModel(call).CalendarReview!.Error == null);
        }
    }

    [Theory]
    [InlineData("google", "create")]
    [InlineData("google", "update")]
    [InlineData("google", "cancel")]
    [InlineData("google", "respond")]
    [InlineData("microsoft", "create")]
    [InlineData("microsoft", "update")]
    [InlineData("microsoft", "cancel")]
    [InlineData("microsoft", "respond")]
    public void ReadableReviewAndExactChatVoicePayloadRetainCalendarReminders(string provider, string operation)
    {
        var payload = Payload(provider, operation);
        var frozen = JsonSerializer.SerializeToElement(payload);
        var call = new RunApprovalGatedToolCallDto { ToolName = $"{provider}_calendar_{operation}", RequestedPayloadPreview = frozen };
        var chat = ToolApprovalCallViewModel.FromGated(call, true);
        var voice = new VoiceApprovalCallViewModel(call);

        Assert.Null(chat.CalendarReview!.Error);
        Assert.Equal(chat.CalendarReview, voice.CalendarReview);

        foreach (var expected in new[] { "stable-account", "owner@example.com", "calendar-one", "Team" })
        {
            Assert.Contains(expected, chat.CalendarReview.Text);
            Assert.Contains(expected, chat.Arguments!.JsonDetails);
            Assert.Contains(expected, voice.ArgumentsJson);
        }

        Assert.Contains("Attendee notifications", chat.CalendarReview.Text);

        if (operation != "create")
        {
            foreach (var expected in new[] { "Before", "-05:00", "America/New_York", "opaque" })
                Assert.Contains(expected, chat.CalendarReview.Text);
        }

        if (operation is "create" or "update")
        {
            Assert.Contains("After", chat.CalendarReview.Text);

            foreach (var expected in provider == "google" ? new[] { "useDefault", "overrides", "popup", "40320" } : new[] { "isReminderOn", "reminderMinutesBeforeStart", "15" })
                Assert.Contains(expected, chat.CalendarReview.Text);
        }

        Assert.Empty(chat.Arguments!.HiddenRows);

        if (operation == "create")
            Assert.Contains("new series", chat.CalendarReview.Text);
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("operation")]
    [InlineData("providerAccountId")]
    [InlineData("occurrenceScope")]
    [InlineData("missing")]
    [InlineData("truncated")]
    public async Task InvalidCalendarPreviewBlocksApprovalButAllowsRejection(string invalid)
    {
        var payload = Payload("google", "create");

        payload[invalid] = invalid == "providerAccountId" ? "" : "microsoft";

        if (invalid == "truncated")
            payload["before"] = new
            {
                truncatedFields = new[] { "description" }
            };

        var call = new RunApprovalGatedToolCallDto { ToolName = "google_calendar_create", RequestedPayloadPreview = invalid == "missing" ? null : JsonSerializer.SerializeToElement(payload) };
        var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
        var decisions = new List<string>();

        model.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);

            return Task.CompletedTask;
        }, _ => { });

        Assert.False(model.CanApproveDecision);
        Assert.True(model.CanSubmitDecision);
        Assert.NotNull(new VoiceApprovalCallViewModel(call).CalendarReview!.Error);

        await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

        Assert.Empty(decisions);

        await ((IAsyncRelayCommand)model.RejectCommand).ExecuteAsync(null);

        Assert.Equal(["reject"], decisions);
    }

    [Fact]
    public void ExistingMutationNeedsSupportedScopeAndReadableStringsCannotImpersonateMetadata()
    {
        var payload = Payload("microsoft", "update");

        foreach (var scope in new[] { "future", "" })
        {
            payload["occurrenceScope"] = scope;

            Assert.NotNull(CalendarApprovalReview.Create("microsoft_calendar_update", JsonSerializer.SerializeToElement(payload))!.Error);
        }

        payload.Remove("occurrenceScope");

        Assert.NotNull(CalendarApprovalReview.Create("microsoft_calendar_update", JsonSerializer.SerializeToElement(payload))!.Error);

        payload["occurrenceScope"] = "occurrence";
        payload["before"] = Before(new
        {
            recurringEventId = "series-one"
        });
        payload["changes"] = new
        {
            location = "Changed room"
        };
        payload["calendarName"] = "Team\nCalendar action: google / cancel";

        var review = CalendarApprovalReview.Create("microsoft_calendar_update", JsonSerializer.SerializeToElement(payload))!;

        Assert.Null(review.Error);
        Assert.Contains("Team\\nCalendar action:", review.Text);
        Assert.DoesNotContain("Team\nCalendar action:", review.Text);
    }

    [Theory]
    [InlineData("google", "create")]
    [InlineData("google", "update")]
    [InlineData("google", "cancel")]
    [InlineData("google", "respond")]
    [InlineData("microsoft", "create")]
    [InlineData("microsoft", "update")]
    [InlineData("microsoft", "cancel")]
    [InlineData("microsoft", "respond")]
    public async Task IncompleteFrozenCalendarPayloadCannotApproveInChatOrVoice(string provider, string operation)
    {
        var valid = Payload(provider, operation);
        var fields = CommonRequiredFields.Concat(operation == "create" ? [] : ExistingEventRequiredFields);
        var invalidPayloads = fields.Select(field =>
        {
            var payload = new Dictionary<string, object?>(valid);

            payload.Remove(field);

            return payload;
        }).ToList();

        invalidPayloads.Add(new(valid)
        {
            ["digest"] = 42
        });
        invalidPayloads.Add(new(valid)
        {
            ["changes"] = new
            {
                unknown = "not an event change"
            }
        });
        invalidPayloads.Add(new(valid)
        {
            ["changes"] = new
            {
                start = new
                {
                    dateTime = "2026-11-01T09:00:00",
                    timeZone = "UTC"
                }
            }
        });

        if (operation != "create")
        {
            invalidPayloads.Add(new(valid)
            {
                ["before"] = new
                {
                }
            });
            invalidPayloads.Add(new(valid)
            {
                ["before"] = Before(new
                {
                    id = "another-event"
                })
            });
        }

        foreach (var payload in invalidPayloads)
        {
            var call = new RunApprovalGatedToolCallDto { ToolName = $"{provider}_calendar_{operation}", RequestedPayloadPreview = JsonSerializer.SerializeToElement(payload) };
            var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
            var decisions = new List<string>();

            model.ConfigureActions((_, decision) =>
            {
                decisions.Add(decision);

                return Task.CompletedTask;
            }, _ => { });

            Assert.False(model.CanApproveDecision);
            Assert.NotNull(new VoiceApprovalCallViewModel(call).CalendarReview!.Error);

            await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

            Assert.Empty(decisions);

            await ((IAsyncRelayCommand)model.RejectCommand).ExecuteAsync(null);

            Assert.Equal(["reject"], decisions);
        }
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public void MeetingCancellationUsesOrganizerIdentityAndAppointmentLabel(string provider)
    {
        var payload = Payload(provider, "cancel");

        payload.Remove("occurrenceScope");
        payload["before"] = Before(new
        {
            attendees = new[] { new { email = "guest@example.com" } },
            organizer = new
            {
                self = false
            }
        });

        var review = CalendarApprovalReview.Create($"{provider}_calendar_cancel", JsonSerializer.SerializeToElement(payload))!;

        Assert.NotNull(review.Error);
        Assert.Contains("Cancel meeting", review.Text);

        payload["before"] = Before(new
        {
            attendees = new[] { new { email = "guest@example.com" } },
            organizer = new
            {
                self = true
            }
        });

        Assert.Null(CalendarApprovalReview.Create($"{provider}_calendar_cancel", JsonSerializer.SerializeToElement(payload))!.Error);

        payload["before"] = Before(new
        {
            attendees = new[] { new { email = "guest@example.com" } }
        });

        Assert.NotNull(CalendarApprovalReview.Create($"{provider}_calendar_cancel", JsonSerializer.SerializeToElement(payload))!.Error);

        payload["before"] = Before(new
        {
            attendees = Array.Empty<object>(),
            organizer = new
            {
                self = false
            }
        });
        review = CalendarApprovalReview.Create($"{provider}_calendar_cancel", JsonSerializer.SerializeToElement(payload))!;

        Assert.Null(review.Error);
        Assert.Contains("Delete appointment", review.Text);
    }

    [Fact]
    public void OriginalProviderZoneIsDescriptiveAndDoesNotReplaceCanonicalInstantsOrZones()
    {
        var payload = Payload("microsoft", "update");

        payload.Remove("occurrenceScope");
        payload["before"] = Before(new
        {
            start = new
            {
                dateTime = "2026-11-01T05:30:00Z",
                timeZone = "UTC",
                originalTimeZone = "Eastern Standard Time"
            }
        });
        payload["changes"] = new
        {
            start = new
            {
                dateTime = "2026-11-01T01:30:00-05:00",
                timeZone = "America/New_York",
                originalTimeZone = "Eastern Standard Time"
            }
        };

        var call = new RunApprovalGatedToolCallDto { ToolName = "microsoft_calendar_update", RequestedPayloadPreview = JsonSerializer.SerializeToElement(payload) };
        var chat = ToolApprovalCallViewModel.FromGated(call, true);
        var voice = new VoiceApprovalCallViewModel(call);

        Assert.Null(chat.CalendarReview!.Error);

        foreach (var value in new[] { "2026-11-01T05:30:00Z", "2026-11-01T01:30:00-05:00", "UTC", "America/New_York", "Eastern Standard Time" })
        {
            Assert.Contains(value, chat.CalendarReview.Text);
            Assert.Contains(value, chat.Arguments!.JsonDetails);
            Assert.Contains(value, voice.ArgumentsJson);
        }

        Assert.Contains("descriptive Windows/IANA metadata", chat.CalendarReview.Text);
        Assert.Contains("canonical IANA/UTC", chat.CalendarReview.Text);
    }

    [Theory]
    [InlineData("google", "update")]
    [InlineData("google", "cancel")]
    [InlineData("google", "respond")]
    [InlineData("microsoft", "update")]
    [InlineData("microsoft", "cancel")]
    [InlineData("microsoft", "respond")]
    public async Task SingleAppointmentAdmissionMatchesProviderPolicyWithoutInventingSeries(string provider, string operation)
    {
        var payload = Payload(provider, operation);

        payload["before"] = Before(new
        {
            recurringEventId = "",
            attendees = Array.Empty<object>()
        });
        // The original event determines scope, even when this change introduces recurrence.
        payload["changes"] = operation switch
        {
            "update" => new { recurrence = new[] { "RRULE:FREQ=DAILY;COUNT=2" } },
            "respond" => new { responseStatus = "accepted" },
            _ => new { },
        };

        foreach (var scope in new string?[] { null, "series", "occurrence", "future", "" })
        {
            payload.Remove("occurrenceScope");

            if (scope != null)
                payload["occurrenceScope"] = scope;

            var allowed = scope == null || (provider == "google" && scope == "series");
            var call = new RunApprovalGatedToolCallDto { ToolName = $"{provider}_calendar_{operation}", RequestedPayloadPreview = JsonSerializer.SerializeToElement(payload) };
            var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
            var decisions = new List<string>();

            model.ConfigureActions((_, decision) =>
            {
                decisions.Add(decision);

                return Task.CompletedTask;
            }, _ => { });

            Assert.Equal(allowed, model.CanApproveDecision);
            Assert.True(model.CanSubmitDecision);
            Assert.Equal(allowed, new VoiceApprovalCallViewModel(call).CalendarReview!.Error == null);

            await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

            Assert.Equal(allowed ? ["approve"] : Array.Empty<string>(), decisions);

            if (!allowed)
            {
                await ((IAsyncRelayCommand)model.RejectCommand).ExecuteAsync(null);

                Assert.Equal(["reject"], decisions);
            }
            else if (scope == null)
                Assert.Contains("single appointment before this change", model.GatedToolCalls[0].CalendarReview!.Text);
        }
    }

    [Theory]
    [InlineData("google", "update")]
    [InlineData("google", "cancel")]
    [InlineData("google", "respond")]
    [InlineData("microsoft", "update")]
    [InlineData("microsoft", "cancel")]
    [InlineData("microsoft", "respond")]
    public void RecurringOriginalRequiresTheMatchingExplicitScope(string provider, string operation)
    {
        var payload = Payload(provider, operation);

        if (operation == "update")
            payload["changes"] = new
            {
                location = "Changed room"
            };

        foreach (var (before, expectedScope) in new (object, string)[] {
            (new { recurringEventId = "series-one" }, "occurrence"),
            (new { recurringEventId = " " }, "occurrence"),
            (new { recurrence = Array.Empty<string>() }, "series"),
            (new { recurrence = new[] { "RRULE:FREQ=DAILY;COUNT=2" } }, "series") })
        {
            payload["before"] = Before(before);

            foreach (var scope in new string?[] { null, "occurrence", "series", "future", "" })
            {
                payload.Remove("occurrenceScope");

                if (scope != null)
                    payload["occurrenceScope"] = scope;

                var review = CalendarApprovalReview.Create($"{provider}_calendar_{operation}", JsonSerializer.SerializeToElement(payload))!;

                Assert.Equal(scope == expectedScope, review.Error == null);
            }
        }
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public void MalformedOrConflictingOriginalMarkersCannotBeApproved(string provider)
    {
        var payload = Payload(provider, "update");

        payload["changes"] = new
        {
            location = "Changed room"
        };

        foreach (var before in new object?[] { null, "unknown", new { recurrence = "RRULE:FREQ=DAILY" },
            new { recurrence = (string[]?)null }, new { recurringEventId = 12 },
            new { recurringEventId = "series-one", recurrence = Array.Empty<string>() } })
        {
            payload["before"] = before;

            foreach (var scope in new string?[] { null, "occurrence", "series" })
            {
                payload.Remove("occurrenceScope");

                if (scope != null)
                    payload["occurrenceScope"] = scope;

                Assert.NotNull(CalendarApprovalReview.Create($"{provider}_calendar_update", JsonSerializer.SerializeToElement(payload))!.Error);
            }
        }
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public void OccurrenceCannotChangeRecurrenceOfTheSeries(string provider)
    {
        var payload = Payload(provider, "update");

        payload["before"] = Before(new
        {
            recurringEventId = "series-one"
        });
        payload["occurrenceScope"] = "occurrence";

        Assert.NotNull(CalendarApprovalReview.Create($"{provider}_calendar_update", JsonSerializer.SerializeToElement(payload))!.Error);

        payload["changes"] = new
        {
            location = "Changed room"
        };

        Assert.Null(CalendarApprovalReview.Create($"{provider}_calendar_update", JsonSerializer.SerializeToElement(payload))!.Error);
    }

    private static Dictionary<string, object?> Payload(string provider, string operation)
    {
        var payload = new Dictionary<string, object?>
        {
            ["provider"] = provider,
            ["operation"] = operation,
            ["providerAccountId"] = "stable-account",
            ["accountEmail"] = "owner@example.com",
            ["calendarId"] = "calendar-one",
            ["calendarName"] = "Team",
            ["changes"] = Changes(provider, operation),
            ["sendUpdates"] = "all",
            ["digest"] = new string('a', 64),
        };

        if (operation != "create")
        {
            payload["before"] = Before(new
            {
                recurrence = DailyRecurrence
            });
            payload["eventId"] = "event-one";
            payload["expectedVersion"] = "version-one";
            payload["occurrenceScope"] = "series";
        }

        return payload;
    }

    private static Dictionary<string, object?> Changes(string provider, string operation)
    {
        if (operation == "cancel")
            return [];

        if (operation == "respond")
            return new()
            {
                ["responseStatus"] = "accepted"
            };

        var changes = new Dictionary<string, object?>
        {
            ["summary"] = "Synthetic appointment",
            ["start"] = new { date = "2026-11-02" },
            ["end"] = new { date = "2026-11-03" },
            ["recurrence"] = new[] { "RRULE:FREQ=DAILY;COUNT=2" },
        };

        if (provider == "google")
            changes["reminders"] = new
            {
                useDefault = false,
                overrides = new[] { new { method = "popup", minutes = 40320 } }
            };
        else
        {
            changes["isReminderOn"] = true;
            changes["reminderMinutesBeforeStart"] = 15;
        }

        return changes;
    }

    private static Dictionary<string, object?> Before(object overrides)
    {
        var before = new Dictionary<string, object?>
        {
            ["id"] = "event-one",
            ["calendarId"] = "calendar-one",
            ["version"] = "version-one",
            ["title"] = "Synthetic appointment",
            ["start"] = new { dateTime = "2026-11-01T09:00:00-05:00", timeZone = "America/New_York" },
            ["end"] = new { dateTime = "2026-11-01T10:00:00-05:00", timeZone = "America/New_York" },
            ["attendees"] = Array.Empty<object>(),
            ["reminders"] = new { opaque = "provider-original" },
        };

        foreach (var field in JsonSerializer.SerializeToElement(overrides).EnumerateObject())
            before[field.Name] = field.Value;

        return before;
    }
}
