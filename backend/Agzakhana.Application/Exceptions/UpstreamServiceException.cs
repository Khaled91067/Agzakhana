namespace Agzakhana.Application.Exceptions;

/// <summary>
/// Represents a failure communicating with an external/upstream service (such as Gemini AI)
/// carrying a sanitized, client-safe error message while raw upstream diagnostics stay in server logs.
/// </summary>
public class UpstreamServiceException : Exception
{
    public UpstreamServiceException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
