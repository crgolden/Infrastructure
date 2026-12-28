namespace Infrastructure.Services;

using System.Globalization;
using Azure.Messaging.ServiceBus;
using Infrastructure.Models;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Options;

public sealed class AlertService : IAlertService
{
    internal const string From = "noreply@crgolden.com";

    internal const string AlertSubjectPrefix = "[ALERT]";

    internal const string RecoverySubjectPrefix = "[RECOVERY]";

    internal const string SubjectStatusSeparator = "is";

    internal const string ServiceBusClientName = "crgolden";

    internal const string EmailQueueName = "email";

    private const string NoDetails = "No details available";

    private const string AlertBodyFormat = """
                                           <h2 style="color:#dc3545;">Service Alert</h2>
                                           <p><strong>Service:</strong> {0}</p>
                                           <p><strong>Status:</strong> {1}</p>
                                           <p><strong>Details:</strong> {2}</p>
                                           <p><strong>Detected at:</strong> {3:O}</p>
                                           """;

    private const string RecoveryBodyFormat = """
                                              <h2 style="color:#198754;">Service Recovery</h2>
                                              <p><strong>Service:</strong> {0}</p>
                                              <p><strong>Status:</strong> {1}</p>
                                              <p><strong>Details:</strong> {2}</p>
                                              <p><strong>Recovered at:</strong> {3:O}</p>
                                              """;

    private readonly string _to;
    private readonly ServiceBusClient _serviceBusClient;

    public AlertService(IAzureClientFactory<ServiceBusClient> serviceBusClientFactory, IOptions<AlertOptions> options)
    {
        if (IsNullOrWhiteSpace(options.Value.RecipientEmail))
        {
            throw new InvalidOperationException($"Invalid '{nameof(AlertOptions.RecipientEmail)}'.");
        }

        _to = options.Value.RecipientEmail;
        _serviceBusClient = serviceBusClientFactory.CreateClient(ServiceBusClientName);
    }

    public async Task SendAlertAsync(ServiceHealthResult result, CancellationToken cancellationToken = default)
    {
        await SendEmailAsync(
            subject: $"{AlertSubjectPrefix} {result.Name} {SubjectStatusSeparator} {result.Status}",
            htmlBody: FormatBody(AlertBodyFormat, result),
            cancellationToken: cancellationToken);
    }

    public async Task SendRecoveryAsync(ServiceHealthResult result, CancellationToken cancellationToken = default)
    {
        await SendEmailAsync(
            subject: $"{RecoverySubjectPrefix} {result.Name} {SubjectStatusSeparator} {result.Status}",
            htmlBody: FormatBody(RecoveryBodyFormat, result),
            cancellationToken: cancellationToken);
    }

    private static string FormatBody(string bodyFormat, ServiceHealthResult result) =>
        Format(
            CultureInfo.InvariantCulture,
            bodyFormat,
            result.Name,
            result.Status,
            result.Description ?? NoDetails,
            result.CheckedAt);

    private async Task SendEmailAsync(
        string subject,
        string htmlBody,
        CancellationToken cancellationToken)
    {
        var message = new ServiceBusMessage(htmlBody)
        {
            ReplyTo = From,
            Subject = subject,
            To = _to
        };
        var serviceBusSender = _serviceBusClient.CreateSender(EmailQueueName);
        await serviceBusSender.SendMessageAsync(message, cancellationToken);
    }
}
