namespace Infrastructure;

using Microsoft.AspNetCore.Authorization;

internal static class AuthorizationPolicies
{
    internal const string RoleClaimType = "role";

    internal const string ViewerRole = "infrastructure.viewer";

    internal const string InfrastructureIdentityScope = "infrastructure";

    internal static void RequireViewerByDefault(AuthorizationOptions options) =>
        options.DefaultPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireClaim(RoleClaimType, ViewerRole)
            .Build();
}
