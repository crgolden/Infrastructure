namespace Infrastructure.Tests.Unit.HealthChecks;

using System.Data;
using Infrastructure.HealthChecks;
using Infrastructure.Tests.Unit.TestSupport;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

[Trait("Category", "Unit")]
public sealed class SqlServerHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_WhenFactoryThrows_ReturnsUnhealthy()
    {
        // Arrange
        var failureMessage = Generated.NewFailureMessage();
        Func<SqlConnection> factory = () => throw new InvalidOperationException(failureMessage);
        var check = new SqlServerHealthCheck(factory);
        var context = HealthCheckContexts.Create(check, HealthCheckNames.SqlServer);

        // Act
        var result = await check.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(failureMessage, result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenConnectionStringIsInvalid_ReturnsUnhealthy()
    {
        // Arrange
        Func<SqlConnection> factory = () => new SqlConnection(UnreachableSqlConnectionString());
        var check = new SqlServerHealthCheck(factory);
        var context = HealthCheckContexts.Create(check, HealthCheckNames.SqlServer);

        // Act
        var result = await check.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenQuerySucceeds_ReturnsHealthy()
    {
        // Arrange
        var check = new SqlServerHealthCheck(BuildHealthyConnection);
        var context = HealthCheckContexts.Create(check, HealthCheckNames.SqlServer);

        // Act
        var result = await check.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal(RelationalHealthCheck.HealthyDescription, result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenFirstAttemptThrowsAndSecondSucceeds_ReturnsHealthy()
    {
        // Arrange
        var transientFailureMessage = $"transient-{Guid.NewGuid()}";
        var remainingAttempts = new Queue<Func<IDbConnection>>(
        [
            () => throw new InvalidOperationException(transientFailureMessage),
            BuildHealthyConnection,
        ]);
        var check = new SqlServerHealthCheck(() => remainingAttempts.Dequeue()());
        var context = HealthCheckContexts.Create(check, HealthCheckNames.SqlServer);

        // Act
        var result = await check.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal(RelationalHealthCheck.HealthyDescription, result.Description);
        Assert.Empty(remainingAttempts);
    }

    private static string UnreachableSqlConnectionString() =>
        new SqlConnectionStringBuilder
        {
            DataSource = $"{Generated.LoopbackHost},{Generated.NewClosedLoopbackPort()}",
            InitialCatalog = Generated.NewDatabaseName(),
            UserID = Generated.NewSqlLogin(),
            Password = Generated.NewPassword(),
            ConnectTimeout = HealthFixtureConstants.ShortestConnectSeconds,
            Encrypt = false,
        }.ConnectionString;

    private static IDbConnection BuildHealthyConnection()
    {
        var mockCmd = new Mock<IDbCommand>(MockBehavior.Strict);
        mockCmd.SetupSet(c => c.CommandText = RelationalHealthCheck.ProbeCommandText);
        mockCmd.Setup(c => c.ExecuteScalar()).Returns(Generated.NewRowCount());
        mockCmd.Setup(c => c.Dispose());
        var mockConn = new Mock<IDbConnection>(MockBehavior.Strict);
        mockConn.Setup(c => c.Open());
        mockConn.Setup(c => c.CreateCommand()).Returns(mockCmd.Object);
        mockConn.Setup(c => c.Dispose());
        return mockConn.Object;
    }
}
