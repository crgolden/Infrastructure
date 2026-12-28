namespace Infrastructure.HealthChecks;

using System.Data;
using Microsoft.Extensions.DependencyInjection;

public sealed class PostgreSqlHealthCheck : RelationalHealthCheck
{
    public PostgreSqlHealthCheck([FromKeyedServices(HostingConstants.PostgreSqlConnection)] Func<IDbConnection> connectionFactory)
        : base(connectionFactory)
    {
    }
}
