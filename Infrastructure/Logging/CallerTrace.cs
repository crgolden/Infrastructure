namespace Infrastructure.Logging;

using System.Diagnostics;
using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

internal static class CallerTrace
{
    internal const string UserTagName = "enduser.id";

    internal static void Tag(Activity? activity, ClaimsPrincipal user) =>
        activity?.SetTag(UserTagName, user.FindFirstValue(JwtRegisteredClaimNames.Sub));
}
