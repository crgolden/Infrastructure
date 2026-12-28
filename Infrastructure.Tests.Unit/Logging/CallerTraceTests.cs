namespace Infrastructure.Tests.Unit.Logging;

using System.Diagnostics;
using System.Security.Claims;
using Infrastructure.Logging;
using Microsoft.IdentityModel.JsonWebTokens;

[Trait("Category", "Unit")]
public sealed class CallerTraceTests
{
    [Fact]
    public void Tag_NamesTheUser()
    {
        // Arrange
        var userId = Generated.NewUserId().ToString();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, userId)]));
        using var activity = new Activity(Generated.NewLettersOnlyToken());

        // Act
        CallerTrace.Tag(activity, user);

        // Assert
        Assert.Equal(userId, activity.GetTagItem(CallerTrace.UserTagName));
    }

    [Fact]
    public void Tag_LeavesAnAnonymousRequestUntagged()
    {
        // Arrange
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        using var activity = new Activity(Generated.NewLettersOnlyToken());

        // Act
        CallerTrace.Tag(activity, anonymous);

        // Assert
        Assert.Empty(activity.TagObjects);
    }

    [Fact]
    public void Tag_AcceptsARequestThatIsNotTraced()
    {
        // Arrange
        var user = new ClaimsPrincipal(new ClaimsIdentity());

        // Act
        var exception = Record.Exception(() => CallerTrace.Tag(activity: null, user));

        // Assert
        Assert.Null(exception);
    }
}
