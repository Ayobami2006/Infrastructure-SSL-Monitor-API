using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using InfraMonitorApi.Configuration;
using Microsoft.Extensions.Options;

namespace InfraMonitorApi.Services;

public sealed class SslCertificateCapture
{
    public bool Captured { get; private set; }
    public DateTime? ExpiryDateUtc { get; private set; }
    public bool IsValid { get; private set; }
    public string? Issuer { get; private set; }
    public string? Subject { get; private set; }
    public SslPolicyErrors PolicyErrors { get; private set; }

    public void Record(X509Certificate2? certificate, SslPolicyErrors policyErrors)
    {
        Captured = true;
        PolicyErrors = policyErrors;
        IsValid = policyErrors == SslPolicyErrors.None;

        if (certificate is not null)
        {
            ExpiryDateUtc = certificate.NotAfter.ToUniversalTime();
            Issuer = certificate.Issuer;
            Subject = certificate.Subject;
        }
    }
}

public sealed class TargetProbeService(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<MonitorOptions> optionsMonitor,
    ILogger<TargetProbeService> logger) : ITargetProbeService
{
    public const string HttpClientName = "TargetProbeClient";

    public static readonly HttpRequestOptionsKey<SslCertificateCapture> SslCaptureOptionsKey =
        new("InfraMonitor.SslCapture");

    public static HttpClientHandler CreateProbeHttpClientHandler()
    {
        return new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            ServerCertificateCustomValidationCallback = static (request, certificate, _, sslPolicyErrors) =>
            {
                if (request.Options.TryGetValue(SslCaptureOptionsKey, out var capture))
                {
                    capture.Record(certificate, sslPolicyErrors);
                }

                return sslPolicyErrors == SslPolicyErrors.None;
            }
        };
    }

    public async Task<ProbeResult> ProbeAsync(string url, CancellationToken cancellationToken = default)
    {
        var timestampUtc = DateTime.UtcNow;
        var timeoutSeconds = Math.Clamp(optionsMonitor.CurrentValue.TimeoutSeconds, 2, 120);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new ProbeResult(
                timestampUtc,
                0,
                null,
                false,
                "Invalid URL. Only absolute http and https URLs are supported.",
                null,
                null,
                null,
                null);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        var capture = new SslCertificateCapture();
        var client = httpClientFactory.CreateClient(HttpClientName);

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.ConnectionClose = true;
        request.Headers.UserAgent.ParseAdd("InfraMonitorApi/1.0 (+https://github.com/inframonitor)");
        request.Options.Set(SslCaptureOptionsKey, capture);

        var startedAt = Stopwatch.GetTimestamp();
        int? statusCode = null;
        string? errorMessage = null;
        var isHealthy = false;
        Uri effectiveUri = uri;

        try
        {
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token);

            statusCode = (int)response.StatusCode;
            effectiveUri = response.RequestMessage?.RequestUri ?? uri;
            isHealthy = statusCode is >= 200 and < 400;

            if (!isHealthy)
            {
                errorMessage = $"HTTP {statusCode} {response.ReasonPhrase}".Trim();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            errorMessage = $"Request timed out after {timeoutSeconds}s.";
        }
        catch (HttpRequestException ex)
        {
            errorMessage = ex.InnerException is AuthenticationException authEx
                ? $"TLS/SSL error: {authEx.Message}"
                : ex.Message;

            logger.LogWarning(ex, "Probe failed for target {Url}", url);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errorMessage = ex.Message;
            logger.LogWarning(ex, "Unexpected probe failure for target {Url}", url);
        }

        var latencyMs = (long)Math.Round(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);

        // If the connection was reused (e.g., HTTP/2 multiplexing) and the HTTPS cert callback didn't fire,
        // perform a lightweight TLS handshake inspection so SSL expiry is always populated for HTTPS URLs.
        if (!capture.Captured && string.Equals(effectiveUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            await TryInspectCertificateViaTlsAsync(effectiveUri, capture, timeoutCts.Token);
        }

        if (capture.Captured && !capture.IsValid)
        {
            isHealthy = false;
            errorMessage ??= $"SSL certificate validation failed ({capture.PolicyErrors}).";
        }

        return new ProbeResult(
            timestampUtc,
            latencyMs,
            statusCode,
            isHealthy,
            Truncate(errorMessage, 1024),
            capture.Captured ? capture.ExpiryDateUtc : null,
            capture.Captured ? capture.IsValid : null,
            Truncate(capture.Captured ? capture.Issuer : null, 512),
            Truncate(capture.Captured ? capture.Subject : null, 512));
    }

    private async Task TryInspectCertificateViaTlsAsync(
        Uri uri,
        SslCertificateCapture capture,
        CancellationToken cancellationToken)
    {
        try
        {
            using var tcpClient = new TcpClient();
            await tcpClient.ConnectAsync(uri.Host, uri.Port, cancellationToken);

            await using var sslStream = new SslStream(
                tcpClient.GetStream(),
                leaveInnerStreamOpen: false,
                (_, certificate, _, sslPolicyErrors) =>
                {
                    if (certificate is X509Certificate2 cert2)
                    {
                        capture.Record(cert2, sslPolicyErrors);
                    }
                    else if (certificate is not null)
                    {
                        using var loaded = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                        capture.Record(loaded, sslPolicyErrors);
                    }
                    else
                    {
                        capture.Record(null, sslPolicyErrors);
                    }

                    return true; // Allow handshake to finish so we record cert details cleanly
                });

            await sslStream.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions { TargetHost = uri.Host },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Fallback TLS certificate inspection failed for {Host}:{Port}", uri.Host, uri.Port);
        }
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }
}
