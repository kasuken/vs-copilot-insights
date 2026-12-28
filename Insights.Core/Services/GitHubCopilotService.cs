using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using vs_copilot_insights.Models;

namespace vs_copilot_insights.Services;

internal sealed class GitHubCopilotService : ICopilotAccountProvider
{
    private static readonly HttpClient s_httpClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
        DefaultRequestHeaders =
        {
            { "User-Agent", "VS-Copilot-Insights" },
        },
    };

    private readonly HttpClient _httpClient;
    private readonly IGitHubTokenSource _tokens;

    public GitHubCopilotService() : this(s_httpClient, new GitHubCliTokenSource()) { }

    internal GitHubCopilotService(HttpClient httpClient, IGitHubTokenSource tokens)
    {
        _httpClient = httpClient;
        _tokens = tokens;
    }

    public async Task<CopilotUserData> GetCopilotUserDataAsync(string? enterpriseUri, CancellationToken cancellationToken)
    {
        GitHubHostConfiguration host = GitHubHostConfiguration.Parse(enterpriseUri);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            string token = await _tokens.GetTokenAsync(host.Hostname, timeout.Token)
                ?? throw new InvalidOperationException("GitHub CLI authentication unavailable. Install gh and sign in to the configured host with gh auth login.");

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{host.ApiBaseUrl}/copilot_internal/user");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                // Never include server bodies, reason phrases, credentials, or request details in errors.
                throw new HttpRequestException(response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => "GitHub returned 401. Sign in with gh auth login for the configured host.",
                    System.Net.HttpStatusCode.Forbidden => "GitHub returned 403. Check Copilot access and organization policy.",
                    System.Net.HttpStatusCode.NotFound => "GitHub returned 404. The undocumented Copilot endpoint may be unavailable.",
                    System.Net.HttpStatusCode.TooManyRequests => "GitHub returned 429. Wait before retrying.",
                    _ => "GitHub quota request failed. The undocumented endpoint may be unavailable.",
                }, null, response.StatusCode);
            }

            const int maximumBytes = 1_048_576;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                if (buffer.Length + count > maximumBytes)
                {
                    throw new InvalidOperationException("GitHub quota response exceeded the size limit.");
                }
                buffer.Write(chunk, 0, count);
            }

            string json = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
            CopilotUserData data = JsonSerializer.Deserialize<CopilotUserData>(json)
                ?? throw new JsonException();
            if (string.IsNullOrWhiteSpace(data.CopilotPlan) && data.QuotaSnapshots is null)
            {
                throw new JsonException();
            }
            data.RawJson = json;
            return data;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("GitHub quota request timed out. Retry later.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("GitHub returned an invalid quota payload. The undocumented endpoint may have changed.");
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            throw new HttpRequestException("GitHub quota request could not be completed. Check connectivity and the configured host.");
        }
    }
}

internal sealed class GitHubCliTokenSource : IGitHubTokenSource
{
    public async Task<string?> GetTokenAsync(string hostname, CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo("gh")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("auth");
            psi.ArgumentList.Add("token");
            psi.ArgumentList.Add("--hostname");
            psi.ArgumentList.Add(hostname);

            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            });
            Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(output, error, process.WaitForExitAsync(cancellationToken));
            string token = await output;

            return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(token) ? token.Trim() : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Win32Exception)
        {
            return null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
