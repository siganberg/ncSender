using System.Security.Authentication;

namespace NcSender.Server.Accessories;

/// <summary>
/// Recognises a failed secure connection to the activation server. The usual
/// cause is a wrong clock on this computer: the server's certificate then looks
/// expired or not yet valid, although the internet connection is fine.
/// </summary>
public static class ActivationConnection
{
    public const string CheckClockMessage =
        "Cannot make a secure connection to the activation server. Please check that the date and time on this computer are correct.";

    // Not HttpRequestError.SecureConnectionError: that also covers a connection
    // dropped during the handshake, which is a real network failure.
    public static bool IsCertificateError(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is AuthenticationException) return true;
        return false;
    }

    /// <summary>POST that reports a certificate failure as <see cref="CheckClockMessage"/>.</summary>
    public static async Task<HttpResponseMessage> PostAsync(HttpClient http, string url, HttpContent content)
    {
        try { return await http.PostAsync(url, content).ConfigureAwait(false); }
        catch (HttpRequestException ex) when (IsCertificateError(ex))
        {
            throw new InvalidOperationException(CheckClockMessage, ex);
        }
    }
}
