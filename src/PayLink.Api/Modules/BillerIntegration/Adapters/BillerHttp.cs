using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration;

namespace PayLink.Api.Modules.BillerIntegration.Adapters;

public enum BillerHttpOutcome
{
    Response,
    TimedOut,
    ConnectionError,
    Cancelled
}

public sealed record BillerHttpResponse(
    HttpStatusCode? StatusCode,
    string Body,
    string Message,
    bool IsSuccess,
    BillerHttpOutcome Outcome);

public static class BillerHttp
{
    public static Task<BillerHttpResponse> PostJsonAsync(
        HttpClient client,
        string url,
        object body,
        string keyHeader,
        string signatureHeader,
        BillerCredentials credentials,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(body, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        return PostAsync(client, url, json, "application/json", keyHeader, signatureHeader, credentials, timeoutSeconds, cancellationToken);
    }

    public static async Task<BillerHttpResponse> PostAsync(
        HttpClient client,
        string url,
        string body,
        string contentType,
        string keyHeader,
        string signatureHeader,
        BillerCredentials credentials,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        var signature = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(credentials.Secret),
            Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType)
            };
            request.Headers.Add(keyHeader, credentials.KeyId);
            request.Headers.Add(signatureHeader, signature);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            var responseBody = await response.Content.ReadAsStringAsync(linked.Token);
            var message = string.IsNullOrWhiteSpace(responseBody)
                ? response.ReasonPhrase ?? "Biller returned an error."
                : responseBody;
            return new BillerHttpResponse(
                response.StatusCode,
                responseBody,
                message,
                response.IsSuccessStatusCode,
                BillerHttpOutcome.Response);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BillerHttpResponse(null, "", "The biller did not respond before timeout.", false, BillerHttpOutcome.TimedOut);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException)
        {
            return new BillerHttpResponse(null, "", "Connection to the biller failed.", false, BillerHttpOutcome.ConnectionError);
        }
    }
}
