using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Portal.Api.Notifications;
using Portal.Contracts.Auth;
using Portal.Contracts.Recruitment;
using Portal.Contracts.Notifications;

namespace Portal.IntegrationTests;

public sealed class InterviewBookingTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private readonly DateTimeOffset start = new(DateTime.UtcNow.Date.AddDays(30).AddHours(10), TimeSpan.Zero);

    private Task<object?> PendingAsync(Guid bookingId) =>
        fixture.QueryAsync("SELECT count(*) FROM portal.scheduled_notifications WHERE booking_id=$1", bookingId);

    [Fact]
    public async Task PreferenceChangesRebuildOnlyPendingRemindersAndCancellationClearsTheQueue()
    {
        const string path = "/api/notifications/preferences";
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        var booking = await BookAsync(candidate, context, context.SlotId);
        Assert.Equal(4L, await PendingAsync(booking.Id));

        var disabled = new NotificationPreferences(Reminder24Hours: false, Reminder1Hour: false);
        (await candidate.PutAsJsonAsync(path, disabled)).EnsureSuccessStatusCode();
        Assert.Equal(2L, await PendingAsync(booking.Id));
        (await candidate.PutAsJsonAsync(path, new NotificationPreferences())).EnsureSuccessStatusCode();
        Assert.Equal(4L, await PendingAsync(booking.Id));

        await RunRemindersAsync(start.AddHours(-24));
        Assert.Equal(2L, await PendingAsync(booking.Id));
        (await candidate.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(0L, await PendingAsync(booking.Id));
        Assert.Empty(await RemindersAsync(candidate));
    }

    [Fact]
    public async Task LateWorkerDeliversOnlyTheLatestValidReminder()
    {
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        var booking = await BookAsync(candidate, context, context.SlotId);
        await RunRemindersAsync(start.AddMinutes(-35));
        Assert.Equal("Pohovor začne brzy", Assert.Single(await RemindersAsync(candidate)).Title);
        Assert.Equal(0L, await PendingAsync(booking.Id));
    }

    [Fact]
    public async Task CustomRemindersRunPerRecipientAndDoNotRepeatAfterEditing()
    {
        const string path = "/api/notifications/preferences";
        using var candidate = fixture.CreateClient();
        using var hr = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        hr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        await BookAsync(candidate, context, context.SlotId);
        var custom = new NotificationPreferences(FirstReminderMinutes: 150, SecondReminderMinutes: 15);
        (await candidate.PutAsJsonAsync(path, custom)).EnsureSuccessStatusCode();
        Assert.Equal(custom, await candidate.GetFromJsonAsync<NotificationPreferences>(path));
        (await hr.PutAsJsonAsync(path, new NotificationPreferences(FirstReminderMinutes: 30,
            SecondReminderMinutes: 2880))).EnsureSuccessStatusCode();

        await RunRemindersAsync(start.AddDays(-2));
        Assert.Single(await RemindersAsync(hr));
        await RunRemindersAsync(start.AddMinutes(-151));
        Assert.Empty(await RemindersAsync(candidate));
        await RunRemindersAsync(start.AddMinutes(-150));
        Assert.Single(await RemindersAsync(candidate));
        (await candidate.PutAsJsonAsync(path, custom with { FirstReminderMinutes = 90 })).EnsureSuccessStatusCode();
        await RunRemindersAsync(start.AddMinutes(-90));
        await RunRemindersAsync(start.AddMinutes(-30));
        Assert.Equal(2, (await RemindersAsync(hr)).Length);
        Assert.Single(await RemindersAsync(candidate));
        await RunRemindersAsync(start.AddMinutes(-15));
        Assert.Equal(2, (await RemindersAsync(candidate)).Length);
    }

    [Fact]
    public async Task ReminderTimesMustBeInRangeAndDistinctWhenEnabled()
    {
        using var candidate = fixture.CreateClient();
        await RegisterAsync(candidate);
        const string path = "/api/notifications/preferences";
        foreach (var invalid in new[]
        {
            new NotificationPreferences(FirstReminderMinutes: 0),
            new NotificationPreferences(SecondReminderMinutes: 10081),
            new NotificationPreferences(FirstReminderMinutes: 60)
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await candidate.PutAsJsonAsync(path, invalid)).StatusCode);
        var limits = new NotificationPreferences(FirstReminderMinutes: 10080, SecondReminderMinutes: 1);
        (await candidate.PutAsJsonAsync(path, limits)).EnsureSuccessStatusCode();
        Assert.Equal(limits, await candidate.GetFromJsonAsync<NotificationPreferences>(path));
        (await candidate.PutAsJsonAsync(path, new NotificationPreferences(Reminder1Hour: false,
            FirstReminderMinutes: 60))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task InterviewPreferencesApplyToEachRecipientAndReminderSeparately()
    {
        const string url = "/api/notifications";
        const string preferences = url + "/preferences";
        using var candidate = fixture.CreateClient();
        using var hr = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        hr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        (await candidate.PutAsJsonAsync(preferences,
            new NotificationPreferences(Interviews: false, Reminder24Hours: false))).EnsureSuccessStatusCode();
        (await hr.PutAsJsonAsync(preferences,
            new NotificationPreferences(Interviews: false, Team: false, Reminder1Hour: false))).EnsureSuccessStatusCode();
        await CreateSlotAsync(context, start.AddHours(3));
        await BookAsync(candidate, context, context.SlotId);
        Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal("Nová přihláška", Assert.Single((await hr.GetFromJsonAsync<NotificationResponse[]>(url))!).Title);

        await RunRemindersAsync(start.AddHours(-24));
        Assert.Empty(await RemindersAsync(candidate));
        Assert.Equal("Připomínka pohovoru", Assert.Single(await RemindersAsync(hr)).Title);
        await RunRemindersAsync(start.AddHours(-1));
        Assert.Equal("Pohovor začne brzy", Assert.Single(await RemindersAsync(candidate)).Title);
        Assert.Single(await RemindersAsync(hr));
        await fixture.QueryAsync("UPDATE portal.company_members SET is_active=false WHERE id=$1", context.MemberId);
        Assert.Empty((await hr.GetFromJsonAsync<NotificationResponse[]>(url))!);
    }

    [Fact]
    public async Task RemindersReachBothParticipantsOncePerCheckpointAndDisappearOnCancellation()
    {
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        using var hr = fixture.CreateClient();
        hr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        var booking = await BookAsync(candidate, context, context.SlotId);

        await RunRemindersAsync(start.AddHours(-24).AddSeconds(-1));
        Assert.Empty(await RemindersAsync(candidate));
        await Task.WhenAll(RunRemindersAsync(start.AddHours(-24)), RunRemindersAsync(start.AddHours(-24)));
        await RunRemindersAsync(start.AddHours(-2));
        var first = Assert.Single(await RemindersAsync(candidate));
        Assert.Equal("Připomínka pohovoru", first.Title);
        Assert.Equal(context.ApplicationId, first.ApplicationId);
        Assert.Null(first.CompanyId);
        Assert.False(first.IsRead);
        var local = TimeZoneInfo.ConvertTime(start, TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague"));
        Assert.Contains($"{local:d. M. yyyy} v {local:HH:mm} (čas v Praze) · Developer · Test company", first.Context);
        Assert.DoesNotContain("meet.example.com", first.Context);
        var hrNotice = Assert.Single(await RemindersAsync(hr));
        Assert.Equal(context.CompanyId, hrNotice.CompanyId);
        Assert.Equal(context.ApplicationId, hrNotice.ApplicationId);
        Assert.EndsWith("Developer · Test User", hrNotice.Context);

        (await candidate.PutAsync($"/api/notifications/{first.Id}/read", null)).EnsureSuccessStatusCode();
        await RunRemindersAsync(start.AddHours(-1));
        await RunRemindersAsync(start.AddMinutes(-10));
        var both = await RemindersAsync(candidate);
        Assert.Equal(2, both.Length);
        Assert.True(both.Single(n => n.Id == first.Id).IsRead);
        Assert.Equal("Pohovor začne brzy", both.Single(n => !n.IsRead).Title);
        Assert.Equal(2, (await RemindersAsync(hr)).Length);

        (await candidate.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).EnsureSuccessStatusCode();
        await RunRemindersAsync(start.AddMinutes(-5));
        Assert.Empty(await RemindersAsync(candidate));
        Assert.Empty(await RemindersAsync(hr));
    }

    [Fact]
    public async Task RemindersSkipMissedCheckpointsAndIneligibleBookings()
    {
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        var booking = await BookAsync(candidate, context, context.SlotId);
        await RunRemindersAsync(start);
        Assert.Equal(0L, await PendingAsync(booking.Id));
        Assert.Empty(await RemindersAsync(candidate));

        await fixture.QueryAsync("UPDATE portal.interview_bookings SET booked_at=$2 WHERE id=$1",
            booking.Id, start.AddHours(-3));
        await RunRemindersAsync(start.AddHours(-2));
        Assert.Empty(await RemindersAsync(candidate));
        await RunRemindersAsync(start.AddMinutes(-35));
        Assert.Equal("Pohovor začne brzy", Assert.Single(await RemindersAsync(candidate)).Title);
    }

    [Theory]
    [InlineData("UPDATE portal.applications SET status='withdrawn' WHERE id=$1")]
    [InlineData("UPDATE portal.application_stages SET status='skipped', started_at=now(), completed_at=now() WHERE application_id=$1")]
    [InlineData("UPDATE portal.interview_bookings SET status='cancelled', cancelled_at=now() WHERE application_id=$1")]
    [InlineData("UPDATE portal.interview_slots SET is_active=false WHERE id IN (SELECT slot_id FROM portal.interview_bookings WHERE application_id=$1)")]
    public async Task InactiveInterviewsDoNotGenerateReminders(string update)
    {
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        await BookAsync(candidate, context, context.SlotId);
        await fixture.QueryAsync(update, context.ApplicationId);
        await RunRemindersAsync(start.AddHours(-24));
        await RunRemindersAsync(start.AddHours(-1));
        Assert.Empty(await RemindersAsync(candidate));
    }

    private async Task RunRemindersAsync(DateTimeOffset now)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
        await inbox.ProcessReminderBatchAsync(now, CancellationToken.None);
    }

    private static async Task<NotificationResponse[]> RemindersAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<NotificationResponse[]>("/api/notifications"))!
            .Where(item => item.Title is "Připomínka pohovoru" or "Pohovor začne brzy").ToArray();

    [Fact]
    public async Task InterviewAndRecruitmentNotificationsRespectMembershipAndIgnoreRepeatedUpdates()
    {
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        using var hr = fixture.CreateClient();
        hr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        const string url = "/api/notifications";
        var slot = Assert.Single((await candidate.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Equal("Nový termín pohovoru", slot.Title);
        var booking = await BookAsync(candidate, context, context.SlotId);
        (await candidate.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(3, await hr.GetFromJsonAsync<int>($"{url}/unread-count"));

        await fixture.QueryAsync("UPDATE portal.application_stages SET status='skipped', started_at=now(), completed_at=now() WHERE application_id=$1", context.ApplicationId);
        for (var i = 0; i < 2; i++)
            await fixture.QueryAsync("UPDATE portal.applications SET status='accepted' WHERE id=$1", context.ApplicationId);
        Assert.Equal(3, await candidate.GetFromJsonAsync<int>($"{url}/unread-count"));
        await fixture.QueryAsync("UPDATE portal.company_members SET is_active=false WHERE id=$1", context.MemberId);
        var ended = Assert.Single((await hr.GetFromJsonAsync<NotificationResponse[]>(url))!);
        Assert.Null(ended.ApplicationId);
        Assert.Null(ended.CompanyId);
    }

    [Fact]
    public async Task CandidateCanDiscoverBookCancelAndRebookWhileKeepingHistory()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var available = Assert.Single((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(context.SlotId, available.Id);
        Assert.True(available.IsOnline);
        Assert.Equal(start, available.StartsAt);
        Assert.Equal(start.AddHours(1), available.EndsAt);
        var json = await client.GetStringAsync($"{context.Path}/slots");
        Assert.DoesNotContain("meetingUrl", json);
        Assert.DoesNotContain("meet.example.com", json);
        Assert.Empty((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!);

        var response = await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"{context.Path}/bookings", response.Headers.Location?.AbsolutePath);
        var booking = (await response.Content.ReadFromJsonAsync<InterviewBookingResponse>())!;
        Assert.NotEqual(Guid.Empty, booking.Id);
        Assert.Equal(context.SlotId, booking.SlotId);
        Assert.Equal(context.ApplicationId, booking.ApplicationId);
        Assert.Equal(context.StageId, booking.StageId);
        Assert.Equal(context.JobId, booking.JobOfferId);
        Assert.Equal(context.CompanyId, booking.CompanyId);
        Assert.Equal("confirmed", booking.Status);
        Assert.Equal(start, booking.StartsAt);
        Assert.Equal(start.AddHours(1), booking.EndsAt);
        Assert.Equal("Praha", booking.Location);
        Assert.Equal("https://meet.example.com/interview", booking.MeetingUrl);
        Assert.Null(booking.CancelledAt);
        Assert.NotEqual(default, booking.BookedAt);
        Assert.Equal(booking.BookedAt, booking.UpdatedAt);
        Assert.Equal(booking, Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>(response.Headers.Location))!));
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).StatusCode);
        var cancelled = Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!);
        Assert.Equal(booking with { Status = "cancelled", MeetingUrl = null, Location = null, CancelledAt = cancelled.CancelledAt, UpdatedAt = cancelled.UpdatedAt }, cancelled);
        Assert.NotNull(cancelled.CancelledAt);
        Assert.True(cancelled.CancelledAt >= cancelled.BookedAt);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).StatusCode);
        Assert.Equal(cancelled, Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!));
        Assert.Single((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        var rebooked = await BookAsync(client, context, context.SlotId);
        Assert.NotEqual(cancelled.Id, rebooked.Id);
        Assert.Equal(new[] { cancelled, rebooked }, await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"));
        Assert.Equal("submitted", await fixture.QueryAsync("SELECT status FROM portal.applications WHERE id = $1", context.ApplicationId));
        Assert.Equal("pending", await fixture.QueryAsync("SELECT status FROM portal.application_stages WHERE application_id = $1", context.ApplicationId));
    }

    [Fact]
    public async Task ReassignmentRequiresNewMeetingAndNeverExposesItInCancelledHistory()
    {
        using var first = fixture.CreateClient();
        var context = await CreateScenarioAsync(first);
        using var second = fixture.CreateClient();
        var candidate = await RegisterAsync(second);
        var other = context with
        {
            CandidateId = candidate.Id,
            ApplicationId = await CreateApplicationAsync(candidate.Id, context.JobId, context.CompanyId, context.StageId)
        };
        using var hr = fixture.CreateClient();
        hr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        var booking = await BookAsync(first, context, context.SlotId);
        Assert.Equal(HttpStatusCode.NotFound, (await second.GetAsync($"{context.Path}/bookings")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await first.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).StatusCode);

        Assert.Empty((await second.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{other.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await second.PostAsJsonAsync($"{other.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId))).StatusCode);
        var restricted = Assert.Single((await hr.GetFromJsonAsync<InterviewSlotResponse[]>(context.HrPath))!);
        Assert.True(restricted.IsMeetingLinkRestricted);
        Assert.Equal(booking.MeetingUrl, restricted.MeetingUrl);

        const string replacement = "https://meet.example.com/new-interview";
        var update = await hr.PutAsJsonAsync($"{context.HrPath}/{context.SlotId}",
            new UpsertInterviewSlotRequest(context.MemberId, start, start.AddHours(1), "Brno", replacement));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.False((await update.Content.ReadFromJsonAsync<InterviewSlotResponse>())!.IsMeetingLinkRestricted);
        Assert.DoesNotContain(replacement, await second.GetStringAsync($"{other.Path}/slots"));
        Assert.Equal(replacement, (await BookAsync(second, other, context.SlotId)).MeetingUrl);
        var history = await first.GetAsync($"{context.Path}/bookings");
        Assert.True(history.Headers.CacheControl?.NoStore);
        var cancelled = Assert.Single((await history.Content.ReadFromJsonAsync<InterviewBookingResponse[]>())!);
        Assert.Null(cancelled.MeetingUrl);
        Assert.Null(cancelled.Location);
        Assert.Equal(HttpStatusCode.NotFound, (await first.GetAsync($"{other.Path}/bookings")).StatusCode);
    }

    [Fact]
    public async Task TwoCandidatesCannotClaimSameMeetingAcrossDifferentSlots()
    {
        using var first = fixture.CreateClient();
        using var second = fixture.CreateClient();
        var context = await CreateScenarioAsync(first);
        var otherId = await CreateApplicationAsync((await RegisterAsync(second)).Id, context.JobId, context.CompanyId, context.StageId);
        var otherSlot = await CreateSlotAsync(context, start.AddHours(2));
        var responses = await Task.WhenAll(
            first.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId)),
            second.PostAsJsonAsync($"/api/applications/{otherId}/stages/{context.StageId}/bookings", new CreateInterviewBookingRequest(otherSlot)));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task PreviouslyPublishedMeetingCannotBeClaimedByAnyCandidate()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        await fixture.QueryAsync("""
            INSERT INTO portal.interview_meeting_links (company_id, link_hash)
            SELECT company_id, portal.meeting_link_hash(meeting_url) FROM portal.interview_slots WHERE id = $1
            """, context.SlotId);
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId))).StatusCode);
    }

    [Fact]
    public async Task InPersonSlotCanBeReassignedWithoutChangingLocation()
    {
        using var first = fixture.CreateClient();
        var context = await CreateScenarioAsync(first);
        await fixture.QueryAsync("UPDATE portal.interview_slots SET meeting_url = NULL WHERE id = $1", context.SlotId);
        var available = Assert.Single((await first.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.False(available.IsOnline);
        var booking = await BookAsync(first, context, context.SlotId);
        Assert.Equal(HttpStatusCode.NoContent, (await first.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).StatusCode);
        using var second = fixture.CreateClient();
        var otherId = await CreateApplicationAsync((await RegisterAsync(second)).Id, context.JobId, context.CompanyId, context.StageId);
        var next = await BookAsync(second, context with { ApplicationId = otherId }, context.SlotId);
        Assert.Null(next.MeetingUrl);
        Assert.Equal("Praha", next.Location);
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("rejected")]
    [InlineData("withdrawn")]
    public async Task ClosedApplicationsRejectBookingsButAllowCancellingFutureReservations(string status)
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var booking = await BookAsync(client, context, context.SlotId);
        await fixture.QueryAsync("UPDATE portal.applications SET status = $2 WHERE id = $1", context.ApplicationId, status);
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId))).StatusCode);
        Assert.Equal(booking, Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).StatusCode);
        Assert.Equal(status, await fixture.QueryAsync("SELECT status FROM portal.applications WHERE id = $1", context.ApplicationId));
    }

    [Theory]
    [InlineData("passed")]
    [InlineData("failed")]
    [InlineData("skipped")]
    public async Task CompletedStagesRejectNewBookings(string status)
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        await fixture.QueryAsync("""
            UPDATE portal.application_stages SET status = $2, started_at = now(), completed_at = now()
            WHERE application_id = $1
            """, context.ApplicationId, status);
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId))).StatusCode);
    }

    [Fact]
    public async Task InProgressApplicationAndStageCanBookAfterTheOfferIsClosed()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        await fixture.QueryAsync("UPDATE portal.applications SET status = 'in_progress' WHERE id = $1", context.ApplicationId);
        await fixture.QueryAsync("UPDATE portal.application_stages SET status = 'in_progress', started_at = now() WHERE application_id = $1", context.ApplicationId);
        await fixture.QueryAsync("UPDATE portal.job_offers SET status = 'closed' WHERE id = $1", context.JobId);
        Assert.Single((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        await BookAsync(client, context, context.SlotId);
    }

    [Theory]
    [InlineData("UPDATE portal.interview_slots SET is_active = false WHERE id = $1")]
    [InlineData("UPDATE portal.interview_slots SET starts_at = now() - interval '2 hours', ends_at = now() - interval '1 hour' WHERE id = $1")]
    [InlineData("UPDATE portal.company_members SET is_active = false WHERE id = (SELECT interviewer_member_id FROM portal.interview_slots WHERE id = $1)")]
    [InlineData("UPDATE portal.users SET is_active = false WHERE id = (SELECT m.user_id FROM portal.company_members m JOIN portal.interview_slots s ON s.interviewer_member_id = m.id WHERE s.id = $1)")]
    [InlineData("UPDATE portal.users SET role_id = (SELECT id FROM portal.roles WHERE name = 'candidate') WHERE id = (SELECT m.user_id FROM portal.company_members m JOIN portal.interview_slots s ON s.interviewer_member_id = m.id WHERE s.id = $1)")]
    public async Task UnavailableSlotsAreHiddenAndCannotBeBooked(string sql)
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        await fixture.QueryAsync(sql, context.SlotId);
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId))).StatusCode);
        Assert.Equal(0L, await fixture.QueryAsync("SELECT count(*) FROM portal.interview_bookings WHERE application_id = $1", context.ApplicationId));
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("no_show")]
    [InlineData("confirmed")]
    public async Task FinalOrPastBookingsCannotBeCancelled(string status)
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var booking = await BookAsync(client, context, context.SlotId);
        await fixture.QueryAsync("UPDATE portal.interview_bookings SET status = $2 WHERE id = $1", booking.Id, status);
        if (status == "confirmed")
            await fixture.QueryAsync("""
                UPDATE portal.interview_slots SET starts_at = now() - interval '2 hours', ends_at = now() - interval '1 hour' WHERE id = $1
                """, context.SlotId);
        var before = Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!);
        Assert.Null(before.MeetingUrl);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"{context.Path}/bookings/{booking.Id}")).StatusCode);
        Assert.Equal(before, Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!));
    }

    [Fact]
    public async Task CandidateCannotHoldTwoBookingsForOneApplicationStage()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var secondSlot = await CreateSlotAsync(context, start.AddHours(2));
        var booking = await BookAsync(client, context, context.SlotId);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(secondSlot))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal(booking, Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!));
    }

    [Fact]
    public async Task OverlappingCandidateInterviewsAcrossCompaniesAreRejectedButAdjacentOnesAreAllowed()
    {
        using var client = fixture.CreateClient();
        var first = await CreateScenarioAsync(client);
        var second = await CreateScenarioAsync(client, first.CandidateId);
        await BookAsync(client, first, first.SlotId);
        Assert.Empty((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{second.Path}/slots"))!);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync($"{second.Path}/bookings", new CreateInterviewBookingRequest(second.SlotId))).StatusCode);
        var adjacent = await CreateSlotAsync(second, start.AddHours(1));
        Assert.Equal(adjacent, Assert.Single((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{second.Path}/slots"))!).Id);
        await BookAsync(client, second, adjacent);
    }

    [Fact]
    public async Task ResourcesAreScopedToTheCandidateApplicationAndAssignedStage()
    {
        using var client = fixture.CreateClient();
        var first = await CreateScenarioAsync(client);
        var booking = await BookAsync(client, first, first.SlotId);
        var second = await CreateScenarioAsync(client, first.CandidateId);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"{second.Path}/bookings", new CreateInterviewBookingRequest(first.SlotId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{second.Path}/bookings/{booking.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{first.Path}/bookings/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"{second.Path}/bookings", new CreateInterviewBookingRequest(Guid.NewGuid()))).StatusCode);
        foreach (var path in new[]
        {
            $"/api/applications/{Guid.NewGuid()}/stages/{first.StageId}",
            $"/api/applications/{first.ApplicationId}/stages/{second.StageId}"
        })
            await AssertDeniedAsync(client, path, first.SlotId, booking.Id, HttpStatusCode.NotFound);

        var unassignedStage = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position) VALUES ($1, 'Unassigned', 'interview', 2) RETURNING id
            """, first.JobId))!;
        await AssertDeniedAsync(client, $"/api/applications/{first.ApplicationId}/stages/{unassignedStage}", first.SlotId, booking.Id, HttpStatusCode.NotFound);
        var screening = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position) VALUES ($1, 'Screening', 'screening', 3) RETURNING id
            """, first.JobId))!;
        await AssignStageAsync(first.ApplicationId, screening, first.JobId, first.CompanyId);
        await AssertDeniedAsync(client, $"/api/applications/{first.ApplicationId}/stages/{screening}", first.SlotId, booking.Id, HttpStatusCode.NotFound);

        using var outsider = fixture.CreateClient();
        await RegisterAsync(outsider);
        await AssertDeniedAsync(outsider, first.Path, first.SlotId, booking.Id, HttpStatusCode.NotFound);
        Assert.Equal(booking, Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{first.Path}/bookings"))!));
    }

    [Theory]
    [InlineData("UPDATE portal.users SET is_active = false WHERE id = $1", HttpStatusCode.Unauthorized)]
    [InlineData("UPDATE portal.users SET role_id = (SELECT id FROM portal.roles WHERE name = 'company') WHERE id = $1", HttpStatusCode.NotFound)]
    public async Task RevokedCandidateAccessIsRejectedWithAnExistingJwt(string sql, HttpStatusCode expected)
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var booking = await BookAsync(client, context, context.SlotId);
        await fixture.QueryAsync(sql, context.CandidateId);
        await AssertDeniedAsync(client, context.Path, context.SlotId, booking.Id, expected);
        Assert.Equal("confirmed", await fixture.QueryAsync("SELECT status FROM portal.interview_bookings WHERE id = $1", booking.Id));
    }

    [Fact]
    public async Task AnonymousAndCompanyRequestsAreRejected()
    {
        using var candidate = fixture.CreateClient();
        var context = await CreateScenarioAsync(candidate);
        using var client = fixture.CreateClient();
        await AssertDeniedAsync(client, context.Path, context.SlotId, Guid.NewGuid(), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        await AssertDeniedAsync(client, context.Path, context.SlotId, Guid.NewGuid(), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task InvalidIdsAreRejectedAndClientCannotForgeBookingMetadata()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        foreach (var body in new object[] { new CreateInterviewBookingRequest(Guid.Empty), new { }, new { slotId = "invalid" } })
        {
            var invalid = await client.PostAsJsonAsync($"{context.Path}/bookings", body);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType?.MediaType);
        }
        var fakeId = Guid.NewGuid();
        var response = await client.PostAsJsonAsync($"{context.Path}/bookings", new
        {
            slotId = context.SlotId, id = fakeId, applicationId = Guid.NewGuid(), stageId = Guid.NewGuid(),
            companyId = Guid.NewGuid(), jobOfferId = Guid.NewGuid(), status = "completed",
            bookedAt = "2000-01-01T00:00:00Z", cancelledAt = "2000-01-01T00:00:00Z"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var booking = (await response.Content.ReadFromJsonAsync<InterviewBookingResponse>())!;
        Assert.NotEqual(fakeId, booking.Id);
        Assert.Equal(context.ApplicationId, booking.ApplicationId);
        Assert.Equal(context.StageId, booking.StageId);
        Assert.Equal(context.CompanyId, booking.CompanyId);
        Assert.Equal(context.JobId, booking.JobOfferId);
        Assert.Equal("confirmed", booking.Status);
        Assert.Null(booking.CancelledAt);
    }

    [Fact]
    public async Task TwoCandidatesCompetingForOneSlotHaveOneWinner()
    {
        using var first = fixture.CreateClient();
        var context = await CreateScenarioAsync(first);
        using var second = fixture.CreateClient();
        var secondUser = await RegisterAsync(second);
        var secondApp = await CreateApplicationAsync(secondUser.Id, context.JobId, context.CompanyId, context.StageId);
        var secondContext = context with { CandidateId = secondUser.Id, ApplicationId = secondApp };
        var request = new CreateInterviewBookingRequest(context.SlotId);
        var responses = await Task.WhenAll(first.PostAsJsonAsync($"{context.Path}/bookings", request),
            second.PostAsJsonAsync($"{secondContext.Path}/bookings", request));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1L, await fixture.QueryAsync("SELECT count(*) FROM portal.interview_bookings WHERE slot_id = $1 AND status <> 'cancelled'", context.SlotId));
    }

    [Fact]
    public async Task SameCandidateCannotReserveTwoSlotsOfOneStageConcurrently()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var secondSlot = await CreateSlotAsync(context, start.AddHours(2));
        var responses = await Task.WhenAll(
            client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId)),
            client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(secondSlot)));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!);
    }

    [Fact]
    public async Task OverlappingCandidateBookingsAcrossApplicationsHaveOneWinner()
    {
        using var client = fixture.CreateClient();
        var first = await CreateScenarioAsync(client);
        var second = await CreateScenarioAsync(client, first.CandidateId);
        var responses = await Task.WhenAll(
            client.PostAsJsonAsync($"{first.Path}/bookings", new CreateInterviewBookingRequest(first.SlotId)),
            client.PostAsJsonAsync($"{second.Path}/bookings", new CreateInterviewBookingRequest(second.SlotId)));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ConcurrentCancellationsAreIdempotentAndReleaseTheSlot()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        var booking = await BookAsync(client, context, context.SlotId);
        var responses = await Task.WhenAll(client.DeleteAsync($"{context.Path}/bookings/{booking.Id}"),
            client.DeleteAsync($"{context.Path}/bookings/{booking.Id}"));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        Assert.Single((await client.GetFromJsonAsync<AvailableInterviewSlotResponse[]>($"{context.Path}/slots"))!);
        Assert.Equal("cancelled", Assert.Single((await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!).Status);
    }

    [Fact]
    public async Task BookingAndHrDeactivationCannotLeaveABookingOnAnInactiveSlot()
    {
        using var client = fixture.CreateClient();
        var context = await CreateScenarioAsync(client);
        using var hr = fixture.CreateClient();
        hr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", context.HrToken);
        var bookingTask = client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(context.SlotId));
        var deactivateTask = hr.DeleteAsync($"{context.HrPath}/{context.SlotId}");
        await Task.WhenAll(bookingTask, deactivateTask);
        var bookings = (await client.GetFromJsonAsync<InterviewBookingResponse[]>($"{context.Path}/bookings"))!;
        if ((await bookingTask).StatusCode == HttpStatusCode.Created)
        {
            Assert.Equal(HttpStatusCode.Conflict, (await deactivateTask).StatusCode);
            Assert.Single(bookings);
            Assert.Equal(true, await fixture.QueryAsync("SELECT is_active FROM portal.interview_slots WHERE id = $1", context.SlotId));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, (await bookingTask).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await deactivateTask).StatusCode);
            Assert.Empty(bookings);
        }
    }

    private sealed record TestContext(
        Guid CandidateId, Guid CompanyId, Guid MemberId, Guid JobId, Guid StageId, Guid ApplicationId, Guid SlotId, string HrToken)
    {
        public string Path => $"/api/applications/{ApplicationId}/stages/{StageId}";
        public string HrPath => $"/api/companies/{CompanyId}/jobs/{JobId}/stages/{StageId}/slots";
    }

    private async Task<TestContext> CreateScenarioAsync(HttpClient client, Guid? candidateId = null)
    {
        var currentCandidateId = candidateId ?? (await RegisterAsync(client)).Id;
        using var hr = fixture.CreateClient();
        var hrUser = await RegisterAsync(hr, UserRoles.Company);
        var companyId = (Guid)(await fixture.QueryAsync("INSERT INTO portal.companies (name, country_code) VALUES ('Test company', 'CZ') RETURNING id"))!;
        var memberId = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.company_members (company_id, user_id, role) VALUES ($1, $2, 'owner') RETURNING id
            """, companyId, hrUser.Id))!;
        var jobId = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, work_mode, employment_type)
            VALUES ($1, $2, 'Developer', 'Description', 'remote', 'full_time') RETURNING id
            """, companyId, memberId))!;
        var stageId = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position) VALUES ($1, 'Interview', 'interview', 1) RETURNING id
            """, jobId))!;
        var appId = await CreateApplicationAsync(currentCandidateId, jobId, companyId, stageId);
        var initial = new TestContext(currentCandidateId, companyId, memberId, jobId, stageId, appId, Guid.Empty,
            hr.DefaultRequestHeaders.Authorization!.Parameter!);
        return initial with { SlotId = await CreateSlotAsync(initial, start) };
    }

    private async Task<Guid> CreateSlotAsync(TestContext context, DateTimeOffset beginsAt) =>
        (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.interview_slots (job_offer_id, company_id, stage_id, interviewer_member_id, starts_at, ends_at, location, meeting_url)
            VALUES ($1, $2, $3, $4, $5, $6, 'Praha', 'https://meet.example.com/interview') RETURNING id
            """, context.JobId, context.CompanyId, context.StageId, context.MemberId, beginsAt, beginsAt.AddHours(1)))!;

    private async Task<Guid> CreateApplicationAsync(Guid candidateId, Guid jobId, Guid companyId, Guid stageId)
    {
        var appId = (Guid)(await fixture.QueryAsync("""
            INSERT INTO portal.applications (job_offer_id, company_id, candidate_id, profile_snapshot)
            VALUES ($1, $2, $3, '{}') RETURNING id
            """, jobId, companyId, candidateId))!;
        await AssignStageAsync(appId, stageId, jobId, companyId);
        return appId;
    }

    private async Task AssignStageAsync(Guid appId, Guid stageId, Guid jobId, Guid companyId) =>
        await fixture.QueryAsync("""
            INSERT INTO portal.application_stages (application_id, stage_id, job_offer_id, company_id) VALUES ($1, $2, $3, $4)
            """, appId, stageId, jobId, companyId);

    private static async Task<InterviewBookingResponse> BookAsync(HttpClient client, TestContext context, Guid slotId)
    {
        var response = await client.PostAsJsonAsync($"{context.Path}/bookings", new CreateInterviewBookingRequest(slotId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<InterviewBookingResponse>())!;
    }

    private static async Task AssertDeniedAsync(HttpClient client, string path, Guid slotId, Guid bookingId, HttpStatusCode status)
    {
        Assert.Equal(status, (await client.GetAsync($"{path}/slots")).StatusCode);
        Assert.Equal(status, (await client.GetAsync($"{path}/bookings")).StatusCode);
        Assert.Equal(status, (await client.PostAsJsonAsync($"{path}/bookings", new CreateInterviewBookingRequest(slotId))).StatusCode);
        Assert.Equal(status, (await client.DeleteAsync($"{path}/bookings/{bookingId}")).StatusCode);
    }

    private static async Task<UserResponse> RegisterAsync(HttpClient client, string role = UserRoles.Candidate)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = $"{Guid.NewGuid():N}@example.com", Password = "Valid-password-123",
            ConfirmPassword = "Valid-password-123", FirstName = "Test", LastName = "User", Role = role
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return auth.User;
    }
}
