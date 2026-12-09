using System.Net;
using System.Text.Json;

namespace JiraANotion;

/// <summary>
/// Sends requests while respecting the service's speed limit:
/// keeps a minimum pause between calls and retries when the service says "too many requests" or fails temporarily.
/// </summary>
public sealed class ResilientHttpSender(HttpClient httpClient, string serviceName, TimeSpan minimumPauseBetweenRequests)
{
    private const int MaximumAttempts = 5;

    private DateTime lastRequestSentAtUtc = DateTime.MinValue;

    public async Task<JsonDocument> SendForJsonAsync(Func<HttpRequestMessage> buildRequest, CancellationToken cancellationToken)
    {
        for (int attemptNumber = 1; ; attemptNumber++)
        {
            await WaitUntilPauseBetweenRequestsHasPassedAsync(cancellationToken);

            using HttpRequestMessage request = buildRequest();
            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
            lastRequestSentAtUtc = DateTime.UtcNow;
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
                return JsonDocument.Parse(responseBody);

            bool serviceAskedUsToSlowDown = response.StatusCode == HttpStatusCode.TooManyRequests;
            bool serviceFailedTemporarily = (int)response.StatusCode >= 500;
            bool attemptsRemain = attemptNumber < MaximumAttempts;
            bool isWorthRetrying = (serviceAskedUsToSlowDown || serviceFailedTemporarily) && attemptsRemain;
            if (!isWorthRetrying)
                throw new RemoteServiceException(serviceName, response.StatusCode, responseBody);

            await Task.Delay(CalculateWaitBeforeRetry(response, attemptNumber), cancellationToken);
        }
    }

    private async Task WaitUntilPauseBetweenRequestsHasPassedAsync(CancellationToken cancellationToken)
    {
        TimeSpan timeSinceLastRequest = DateTime.UtcNow - lastRequestSentAtUtc;
        TimeSpan remainingPause = minimumPauseBetweenRequests - timeSinceLastRequest;

        bool mustStillWait = remainingPause > TimeSpan.Zero;
        if (mustStillWait)
            await Task.Delay(remainingPause, cancellationToken);
    }

    private static TimeSpan CalculateWaitBeforeRetry(HttpResponseMessage response, int attemptNumber)
    {
        TimeSpan? waitRequestedByService = response.Headers.RetryAfter?.Delta;
        TimeSpan growingWait = TimeSpan.FromSeconds(Math.Pow(2, attemptNumber));
        return waitRequestedByService ?? growingWait;
    }
}
