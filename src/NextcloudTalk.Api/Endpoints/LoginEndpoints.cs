using NextcloudTalk.Api.Auth;

namespace NextcloudTalk.Api.Endpoints;

internal static class LoginEndpoints
{
    public static void MapLoginEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/login");

        // Step 1: the taskpane asks for a login URL and opens it in an Office dialog.
        group.MapPost("/start", async (
            ILoginFlowService loginFlow,
            CancellationToken cancellationToken) =>
        {
            var pending = await loginFlow.StartAsync(cancellationToken);

            return Results.Ok(new
            {
                loginId = pending.LoginId,
                loginUrl = pending.LoginUrl,
                expiresAt = pending.ExpiresAt,
            });
        })
        .WithName("StartLogin");

        // Step 2: the taskpane polls until the user has granted access in the browser.
        group.MapGet("/{loginId}", async (
            string loginId,
            ILoginFlowService loginFlow,
            CancellationToken cancellationToken) =>
        {
            var result = await loginFlow.PollAsync(loginId, cancellationToken);

            return result.Status switch
            {
                LoginStatus.Completed => Results.Ok(new
                {
                    status = "completed",
                    handle = result.CredentialHandle,
                    loginName = result.LoginName,
                }),

                LoginStatus.Pending => Results.Ok(new { status = "pending" }),

                _ => Results.Ok(new { status = "expired" }),
            };
        })
        .WithName("PollLogin");

        // Lets the taskpane show who is signed in, and verifies a stored handle still
        // works before the organizer relies on it inside the appointment form.
        routes.MapGet("/api/session", async (
            HttpContext httpContext,
            ICredentialStore credentialStore,
            CancellationToken cancellationToken) =>
        {
            var (credentials, challenge) = await SessionContext.ResolveAsync(
                httpContext, credentialStore, cancellationToken);

            return challenge ?? Results.Ok(new { loginName = credentials!.LoginName });
        })
        .WithName("GetSession");

        routes.MapDelete("/api/session", async (
            HttpContext httpContext,
            ILoginFlowService loginFlow,
            CancellationToken cancellationToken) =>
        {
            var handle = SessionContext.ReadHandle(httpContext);

            // Signing out without a handle is not an error - there is nothing to undo.
            if (handle is not null)
            {
                await loginFlow.SignOutAsync(handle, cancellationToken);
            }

            return Results.NoContent();
        })
        .WithName("SignOut");
    }
}
