using System.ComponentModel.DataAnnotations;
using NextcloudTalk.Api.Auth;
using NextcloudTalk.Api.Meetings;
using NextcloudTalk.Api.Talk;

namespace NextcloudTalk.Api.Endpoints;

internal static class MeetingEndpoints
{
    /// <summary>
    /// Guard against a runaway attendee list: each attendee costs up to two Nextcloud
    /// round trips, and the appointment form will not wait forever.
    /// </summary>
    private const int MaxAttendees = 200;

    public static void MapMeetingEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/meetings", async (
            CreateMeetingRequest request,
            HttpContext httpContext,
            ICredentialStore credentialStore,
            IMeetingService meetings,
            CancellationToken cancellationToken) =>
        {
            var (credentials, challenge) = await SessionContext.ResolveAsync(
                httpContext, credentialStore, cancellationToken);

            if (challenge is not null)
            {
                return challenge;
            }

            if (Validate(request) is { } validationProblem)
            {
                return validationProblem;
            }

            var response = await meetings.CreateAsync(credentials!, request, cancellationToken);
            return Results.Ok(response);
        })
        .WithName("CreateMeeting");

        // Called when the organizer removes the Talk room from an appointment - after
        // cancelling it, or because they added it by mistake. Outlook cannot tell the
        // add-in that an appointment was cancelled (that needs event-based activation,
        // requirement set 1.10+, which Exchange on-premises does not reach), so this is
        // an explicit action rather than an automatic one.
        routes.MapDelete("/api/meetings/{token}", async (
            string token,
            HttpContext httpContext,
            ICredentialStore credentialStore,
            ITalkClient talk,
            CancellationToken cancellationToken) =>
        {
            var (credentials, challenge) = await SessionContext.ResolveAsync(
                httpContext, credentialStore, cancellationToken);

            if (challenge is not null)
            {
                return challenge;
            }

            if (!IsPlausibleToken(token))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["token"] = ["Kein gültiges Talk-Token."],
                });
            }

            var deleted = await talk.DeleteRoomAsync(credentials!, token, cancellationToken);

            // Either way the room is gone; "deleted" only says who got there first.
            return Results.Ok(new { token, deleted });
        })
        .WithName("DeleteMeeting");
    }

    /// <summary>
    /// Talk tokens are short alphanumeric strings. Checking the shape keeps obviously
    /// bogus input from reaching Nextcloud at all.
    /// </summary>
    private static bool IsPlausibleToken(string token) =>
        token.Length is >= 4 and <= 64 && token.All(char.IsAsciiLetterOrDigit);

    private static IResult? Validate(CreateMeetingRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        var annotationResults = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), annotationResults, validateAllProperties: true))
        {
            foreach (var result in annotationResults)
            {
                var key = result.MemberNames.FirstOrDefault() ?? string.Empty;
                errors[key] = [result.ErrorMessage ?? "Ungültiger Wert."];
            }
        }

        if (request.Start is { } start && request.End is { } end && end <= start)
        {
            errors[nameof(request.End)] = ["Das Ende der Besprechung muss nach dem Start liegen."];
        }

        if (request.Attendees.Length > MaxAttendees)
        {
            errors[nameof(request.Attendees)] =
                [$"Es werden höchstens {MaxAttendees} Teilnehmer pro Besprechung unterstützt."];
        }

        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }
}
