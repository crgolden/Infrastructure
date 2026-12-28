namespace Infrastructure.Tests.Unit;

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[Trait("Category", "Unit")]
public sealed class AuthorizationPoliciesTests
{
    [Fact]
    public async Task DefaultPolicy_AcceptsAViewer()
    {
        // Arrange
        var viewer = SignedIn(new Claim(AuthorizationPolicies.RoleClaimType, AuthorizationPolicies.ViewerRole));

        // Act
        var result = await AuthorizeAsync(viewer);

        // Assert
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task DefaultPolicy_RefusesASignedInUserWithNoRole()
    {
        // Arrange
        var newAccount = SignedIn();

        // Act
        var result = await AuthorizeAsync(newAccount);

        // Assert
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task DefaultPolicy_RefusesASignedInUserWithAnotherRole()
    {
        // Arrange
        var other = SignedIn(new Claim(AuthorizationPolicies.RoleClaimType, Generated.NewLettersOnlyToken()));

        // Act
        var result = await AuthorizeAsync(other);

        // Assert
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task DefaultPolicy_RefusesTheRoleWithoutASignIn()
    {
        // Arrange
        var unauthenticated = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AuthorizationPolicies.RoleClaimType, AuthorizationPolicies.ViewerRole)]));

        // Act
        var result = await AuthorizeAsync(unauthenticated);

        // Assert
        Assert.False(result.Succeeded);
    }

    private static ClaimsPrincipal SignedIn(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, Generated.NewLettersOnlyToken()));

    private static async Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user)
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddAuthorization(AuthorizationPolicies.RequireViewerByDefault)
            .BuildServiceProvider();
        var defaultPolicy = services.GetRequiredService<IOptions<AuthorizationOptions>>().Value.DefaultPolicy;
        return await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, resource: null, defaultPolicy);
    }
}
