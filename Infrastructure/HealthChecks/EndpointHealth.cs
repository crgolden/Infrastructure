namespace Infrastructure.HealthChecks;

using System.Net;
using Microsoft.Extensions.Diagnostics.HealthChecks;

internal static class EndpointHealth
{
    internal const string HttpProtocol = "HTTP";

    internal const string TcpConnected = "TCP connected to";

    internal const string RedisAnswered = "PONG in";

    internal const string Milliseconds = "ms";

    internal const string UnexpectedResponse = "Unexpected response:";

    internal static HealthCheckResult FromStatusOf(HttpResponseMessage response) =>
        response.IsSuccessStatusCode
            ? HealthCheckResult.Healthy(Describe(response.StatusCode))
            : HealthCheckResult.Unhealthy(Describe(response.StatusCode));

    internal static HealthCheckResult ConnectedTo(string host, int port) =>
        HealthCheckResult.Healthy($"{TcpConnected} {host}:{port}");

    internal static HealthCheckResult AnsweredIn(TimeSpan latency) =>
        HealthCheckResult.Healthy($"{RedisAnswered} {latency.TotalMilliseconds:F0} {Milliseconds}");

    internal static HealthCheckResult AnsweredUnexpectedly(string body) =>
        HealthCheckResult.Unhealthy($"{UnexpectedResponse} {body}");

    private static string Describe(HttpStatusCode statusCode) => $"{HttpProtocol} {(int)statusCode}";
}
