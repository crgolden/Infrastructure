namespace Infrastructure.HealthChecks;

using System.Data;
using Microsoft.Extensions.DependencyInjection;

public sealed class SqlServerHealthCheck : RelationalHealthCheck
{
    public SqlServerHealthCheck([FromKeyedServices(HostingConstants.SqlServerConnection)] Func<IDbConnection> connectionFactory)
        : base(connectionFactory)
    {
    }
}
