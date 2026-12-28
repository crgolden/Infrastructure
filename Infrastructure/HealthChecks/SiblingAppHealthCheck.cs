namespace Infrastructure.HealthChecks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

public abstract class SiblingAppHealthCheck : IHealthCheck
{
    internal const string HealthyBody = "Healthy";

    private readonly HttpClient _httpClient;
    private readonly Uri _requestUri;

    protected SiblingAppHealthCheck(HttpClient httpClient, IConfiguration configuration, string configKey)
    {
        _httpClient = httpClient;
        var baseUri = configuration.GetValue<Uri?>(configKey)
            ?? throw new InvalidOperationException($"Invalid '{configKey}'.");
        _requestUri = new Uri(baseUri, EndpointRoutes.Health);
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _httpClient.GetAsync(_requestUri, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return EndpointHealth.FromStatusOf(response);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return string.Equals(body.Trim(), HealthyBody, StringComparison.Ordinal)
                ? EndpointHealth.FromStatusOf(response)
                : EndpointHealth.AnsweredUnexpectedly(body);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy(ex.Message, ex);
        }
    }
}
